using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XEnterprise.Services;

namespace XEnterprise.ViewModels;

public sealed partial class ProviderOptions : ObservableObject
{
    static readonly Dictionary<string, string> Catalog = Load();
    static Dictionary<string, string> Load()
    {
        using var reader = new StreamReader(typeof(ProviderOptions).Assembly.GetManifestResourceStream("XEnterprise.Providers")!);
        var result = new Dictionary<string, string>();
        while (reader.ReadLine() is { } row)
            if (row.Split('|', StringSplitOptions.TrimEntries) is ["", var name, var url, var source, ""] && source.StartsWith("[API](", StringComparison.Ordinal))
                result.Add(name, url);
        return result;
    }

    const string Local = "LM Studio", Custom = "API tùy chỉnh";
    readonly ApiKeys keys;
    internal ProviderOptions(string folder) => keys = new(folder);
    internal HttpClient? Transport { get; set; }
    internal ChatApi? Active { get; private set; }
    internal string Scope => Active?.Scope ?? "";
    internal IReadOnlyList<ModelInfo> Models { get; private set; } = [];
    internal event Action? Applied;
    public string[] Providers { get; } = [Local, Custom, .. Catalog.Keys];

    [ObservableProperty] public partial string Selected { get; set; } = Local;
    [ObservableProperty] public partial string Address { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasToken))] public partial string Token { get; set; } = "";
    [ObservableProperty] public partial string ModelId { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string Status { get; set; } = "";
    public bool HasStatus => Status.Length != 0;
    [ObservableProperty] public partial string Current { get; set; } = Local;
    [ObservableProperty] public partial bool Busy { get; set; }
    public bool IsCustom => Selected == Custom;
    public bool IsApi => Selected != Local;
    public bool HasToken => !string.IsNullOrWhiteSpace(Token);
    public bool HasKey => DraftScope() is { } scope && keys.Has(scope);
    public string KeyHint => HasKey ? "Đã mã hóa · nhập để thay khóa" : "Khóa API";
    public string Notice => Active == null ? "Hỏi model chạy ngay trên máy bạn. Nội dung không gửi ra ngoài."
        : $"Gửi hội thoại tới {Current} · Có thể tính phí.";
    public bool External => Active != null;

    string? DraftScope()
    {
        if (!IsApi) return null;
        try { return new ChatApi(Address, () => "").Scope; }
        catch (ChatException) { return null; }
    }

    partial void OnSelectedChanged(string value)
    {
        draftVersion++;
        Address = Catalog.GetValueOrDefault(value ?? "") ?? "";
        ModelId = Token = Status = "";
        OnPropertyChanged(nameof(IsCustom));
        OnPropertyChanged(nameof(IsApi));
        UpdateKey();
    }

    partial void OnAddressChanged(string value)
    {
        draftVersion++;
        ModelId = "";
        Token = Status = "";
        UpdateKey();
    }

    int draftVersion;
    partial void OnModelIdChanged(string value)
    {
        draftVersion++;
        Status = "";
    }

    void UpdateKey()
    {
        OnPropertyChanged(nameof(HasKey));
        OnPropertyChanged(nameof(KeyHint));
    }

    bool activeUsesKey;

    void Activate(ChatApi? api, IReadOnlyList<ModelInfo> models, bool usesKey = false)
    {
        Models = models;
        activeUsesKey = usesKey;
        Active = api;
        Current = api == null ? Local : Selected + " · " + api.Endpoint.Authority;
        OnPropertyChanged(nameof(External));
        OnPropertyChanged(nameof(Notice));
        Applied?.Invoke();
    }

    [RelayCommand]
    void Forget()
    {
        if (Busy || DraftScope() is not { } scope) return;
        try
        {
            keys.Delete(scope);
            Token = "";
            if (scope == Scope) Activate(null, []);
            UpdateKey();
            Status = "Đã xóa khóa trên máy.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status = "Không thể xóa khóa trên máy."; }
    }

    [RelayCommand]
    void SaveKey()
    {
        if (Busy || !IsApi || !HasToken) return;
        if (PrepareKey() is { } scope)
            Status = scope == Scope && activeUsesKey
                ? "Đã mã hóa bằng Windows DPAPI. Kết nối hiện tại sẽ dùng khóa mới từ yêu cầu tiếp theo."
                : "Đã mã hóa bằng Windows DPAPI. Bấm Áp dụng để dùng dịch vụ này.";
    }

    string? PrepareKey()
    {
        var key = Token.Trim();
        Token = "";
        try
        {
            string scope = DraftScope() ?? throw new ChatException("Kiểm tra URL gốc. Cần HTTPS hoặc HTTP với IP loopback.");
            if (key.Length == 0) return scope;
            if (key.Any(c => c is < '!' or > '~')) throw new ChatException("Khóa API không hợp lệ.");
            keys.Save(scope, key);
            UpdateKey();
            return scope;
        }
        catch (ChatException ex) { Status = ex.Message; }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            Status = "Không lưu được khóa. Kiểm tra quyền ghi và tài khoản Windows.";
        }
        return null;
    }

    [RelayCommand]
    internal async Task ApplyAsync()
    {
        if (Busy) return;
        Busy = true;
        int version = draftVersion;
        Status = "";
        try
        {
            if (!IsApi) { Activate(null, []); return; }
            if (PrepareKey() is not { } scope) return;
            bool authenticated = HasKey;
            var api = new ChatApi(Address, () => authenticated ? ReadKey(scope) : "", Transport);
            if (!authenticated && !IsCustom && !api.Endpoint.IsLoopback) throw new ChatException("Nhập khóa API của dịch vụ này.");
            if (ModelId.Trim() is { Length: > 0 } id) Activate(api, [new(id, id, "", null)], authenticated);
            else
            {
                Status = "Đang tải danh sách model…";
                var models = await api.ListModelsAsync("", CancellationToken.None);
                if (version != draftVersion) return;
                Activate(api, models, authenticated);
            }
            Status = "Đã áp dụng. Mở Trò chuyện để gửi câu hỏi.";
        }
        catch (ChatException ex)
        {
            if (version == draftVersion)
                Status = ex.Message + (Status.Length > 0 ? " Thử nhập ID model trực tiếp." : "");
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            if (version == draftVersion) Status = "Không thể áp dụng kết nối. Kiểm tra dịch vụ và quyền truy cập.";
        }
        finally { Busy = false; }
    }

    string ReadKey(string scope)
    {
        try { return keys.Read(scope); }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new ChatException("Không mở được khóa đã lưu. Nhập lại khóa trong Cài đặt.");
        }
    }
}
