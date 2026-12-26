using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XEnterprise.Services;

namespace XEnterprise.ViewModels;

public sealed partial class UpdatesViewModel : ObservableObject
{
    internal HttpClient Client { get; init; } = ReleaseUpdate.Client;
    internal string Folder { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "X-Enterprise", "Updates");
    CancellationTokenSource? running;
    ReleaseUpdate? ready;
    public string VersionLabel => "X-Enterprise " + ReleaseUpdate.Current;
    [ObservableProperty] public partial string Status { get; private set; } = "Kiểm tra và tải bản mới để cài khi thoát.";
    [ObservableProperty] public partial bool CanCancel { get; private set; }

    [RelayCommand]
    public async Task UpdateAsync()
    {
        if (CanCancel) return;
        using var request = running = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        CanCancel = true;
        Status = "Đang kiểm tra và tải bản mới nếu có…";
        try
        {
            var found = await ReleaseUpdate.DownloadAsync(Client, Folder, request.Token);
            if (running != request) return;
            ready = found;
            Status = ready is null ? "Bạn đang dùng bản mới nhất."
                : $"Đã kiểm tra bản {ready.Version}. Đóng AutoCAD và thoát ứng dụng để cài.";
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or
            InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or
            InvalidOperationException or KeyNotFoundException or FormatException)
        {
            if (running == request)
                Status = e is HttpRequestException or OperationCanceledException
                    ? "Chưa tải được bản cập nhật. Kiểm tra mạng rồi thử lại."
                    : "Không xác minh hoặc lưu được bộ cài. Đã dừng cập nhật.";
        }
        finally
        {
            if (running == request) { running = null; CanCancel = ready is not null; }
        }
    }

    [RelayCommand]
    public void Cancel()
    {
        if (!CanCancel) return;
        var current = running;
        running = null;
        current?.Cancel();
        ready = null;
        CanCancel = false;
        Status = "Đã hủy cập nhật cho lần này.";
    }

    internal void InstallOnExit()
    {
        running?.Cancel();
        if (ready is null) return;
        try { ready.Start(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            // Không chạy khi tệp đã bị đổi, mất hoặc Windows từ chối. Lần mở sau sẽ kiểm lại từ đầu.
        }
    }
}
