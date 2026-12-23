using System.Text.RegularExpressions;

namespace XEnterprise.Launch;

/// <summary>
/// Tải kho mã về bằng Git trong WSL. Giữ các hàng rào của bản X-Launch riêng: chỉ HTTPS hoặc SSH, không hỏi mật khẩu,
/// không chạy hook hay bộ lọc của kho vừa tải, không ghi vào thư mục đã có.
/// </summary>
public static partial class RepoClone
{
    const string Host = @"(?:[A-Za-z0-9][A-Za-z0-9.-]*|\[[0-9A-Fa-f:.]+\])", User = "[A-Za-z0-9_][A-Za-z0-9_.-]*";

    [GeneratedRegex(@"\A(?:https://" + Host + "|ssh://(?:" + User + "@)?" + Host + @")(?::[0-9]{1,5})?/[^/].*\z", RegexOptions.IgnoreCase)]
    private static partial Regex Network { get; }
    [GeneratedRegex(@"\A" + User + "@" + Host + @":(?![-:])/*[^/].*\z")]
    private static partial Regex Scp { get; }
    [GeneratedRegex(@"[\s\\?#\p{Cc}]")]
    private static partial Regex Forbidden { get; }

    static bool IsUrl(string url) => url.Length <= 2048 && !Forbidden.IsMatch(url) && !Uri.UnescapeDataString(url).Any(char.IsControl) &&
        (Scp.IsMatch(url) || Network.IsMatch(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.HostNameType != UriHostNameType.Unknown && uri.Port != 0 && uri.AbsolutePath.Trim('/').Length > 0);

    /// <summary>~/projects/kho/kho: thư mục ngoài chứa cả dự án, clone chính nằm bên trong. Rỗng khi địa chỉ chưa đọc được.</summary>
    public static string Suggest(string url, string parent)
    {
        url = url.Trim();
        if (!IsUrl(url)) return "";
        string name = url.TrimEnd('/').Split('/', ':')[^1];
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.Trim('.').Length == 0 ? "" : parent.TrimEnd('/') + "/" + name + "/" + name;
    }

    public static void Check(string url, string path)
    {
        if (!IsUrl(url)) throw new LaunchProblem("Dùng địa chỉ HTTPS hoặc SSH của kho mã, không kèm tài khoản hay token trong địa chỉ HTTPS.");
        string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Contains(".") || parts.Contains("..")) throw new LaunchProblem("Không dùng . hoặc .. trong đường dẫn.");
        if (parts.Length < (path.StartsWith('~') ? 3 : 2) || parts[^1] != parts[^2])
            throw new LaunchProblem("Kho mã phải nằm trong hai thư mục cùng tên, ví dụ ~/projects/kho/kho.");
    }

    /// <summary>Git không nhận HTTPS:// viết hoa.</summary>
    static string LowerScheme(string url) => url.IndexOf("://", StringComparison.Ordinal) is > 0 and var end ? url[..end].ToLowerInvariant() + url[end..] : url;

    internal static string Script(string url, string path) => $$"""
        url={{SystemLauncher.Quote(LowerScheme(url))}}
        dest={{SystemLauncher.Quote(path)}}
        export GIT_ALLOW_PROTOCOL={{(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "https" : "ssh")}}
        command -v git >/dev/null 2>&1 || exit 61
        case "$dest" in
          '~/'*) [[ $HOME == /* ]] || exit 62; dest="${HOME%/}/${dest:2}" ;;
        esac
        if [[ -e $dest || -L $dest ]]; then exit 63; fi
        mkdir -p -- "${dest%/*}" >/dev/null 2>&1 || exit 64
        if ! mkdir -- "$dest" >/dev/null 2>&1; then
          if [[ -e $dest || -L $dest ]]; then exit 63; fi
          exit 64
        fi
        trap 'rmdir -- "$dest" >/dev/null 2>&1 || :' EXIT
        trap 'exit 124' TERM
        cd / || exit 66
        unset GIT_DIR GIT_WORK_TREE GIT_COMMON_DIR GIT_INDEX_FILE GIT_OBJECT_DIRECTORY GIT_ALTERNATE_OBJECT_DIRECTORIES GIT_CONFIG_COUNT GIT_CONFIG_PARAMETERS
        export GIT_TERMINAL_PROMPT=0 GCM_INTERACTIVE=Never GIT_ASKPASS=/bin/false SSH_ASKPASS=/bin/false SSH_ASKPASS_REQUIRE=never
        export GIT_SSH_VARIANT=ssh GIT_SSH_COMMAND='/usr/bin/ssh -oBatchMode=yes -oStrictHostKeyChecking=yes -oConnectionAttempts=1 -oConnectTimeout=15'
        git -c core.hooksPath=/dev/null -c http.followRedirects=false clone --no-checkout --no-recurse-submodules --template= -- "$url" "$dest" </dev/null >/dev/null 2>&1 || exit 66
        GIT_CONFIG_NOSYSTEM=1 GIT_CONFIG_GLOBAL=/dev/null GIT_ATTR_NOSYSTEM=1 git -c core.hooksPath=/dev/null -c submodule.recurse=false -C "$dest" reset --hard </dev/null >/dev/null 2>&1 || exit 67
        trap - EXIT TERM
        printf '%s\n' "$WSL_DISTRO_NAME"

        """;

    /// <summary>Chỉ nói lý do theo mã thoát. Lời của Git và máy chủ có thể chứa thông tin đăng nhập nên không hiện ra.</summary>
    internal static string Explain(int code) => code switch
    {
        61 => "Bản Linux này chưa có Git. Cài Git rồi thử lại.",
        62 => "Không tìm được thư mục nhà trong Linux. Nhập đường dẫn đầy đủ.",
        63 => "Thư mục đích đã có sẵn. Chọn đường dẫn khác, hoặc xoá ô địa chỉ Git để dùng luôn thư mục đó.",
        64 => "Không tạo được thư mục đích. Kiểm tra đường dẫn và quyền ghi.",
        66 => "Git không tải được kho mã. Kiểm tra địa chỉ, mạng và quyền truy cập. Kho riêng tư cần đăng nhập Git trong Ubuntu trước.",
        67 => "Đã tải dữ liệu nhưng chưa lấy ra được tệp làm việc. Kiểm tra thư mục đích trong Ubuntu.",
        124 or 137 => "Quá 10 phút mà chưa tải xong. Kiểm tra thư mục đích trước khi thử lại.",
        _ => "Chưa tải được kho mã (mã " + code + ").",
    };
}
