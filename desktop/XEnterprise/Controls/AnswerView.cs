using Avalonia;
using Avalonia.Controls;
using MarkView.Avalonia;
using MarkView.Avalonia.SyntaxHighlighting;
using Markdig;
using XEnterprise.ViewModels;

namespace XEnterprise.Controls;

/// <summary>Hiện một câu trả lời Markdown, vẽ tiếp phần mới khi model đang viết.</summary>
public sealed class AnswerView : Decorator
{
    static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseGitHubExtensions()
        .UseThinkingBlocks(new ThinkingBlockOptions
        {
            ThinkingTitle = "Đang suy nghĩ…",
            Title = "Suy nghĩ",
            DurationTitle = time => time.TotalSeconds < 60
                ? $"Đã suy nghĩ {Math.Max(1, (int)time.TotalSeconds)} giây"
                : $"Đã suy nghĩ {(int)time.TotalMinutes} phút {time.Seconds} giây",
        })
        .Build();

    readonly MarkdownViewer viewer = new() { Pipeline = Pipeline, UrlTransform = Filter };
    MarkdownStreamingSession? stream;
    MessageViewModel? message;

    public AnswerView()
    {
        viewer.UseTextMateHighlighting();
        Child = viewer;
    }

    /// <summary>
    /// Câu trả lời của model là dữ liệu không tin cậy. Ảnh từ xa bị bỏ vì chỉ riêng địa chỉ ảnh đã có thể mang nội
    /// dung hội thoại ra ngoài; liên kết chỉ mở khi người dùng bấm và chỉ với trang web hoặc email.
    /// </summary>
    internal static string? Filter(string url, MarkdownUrlKind kind) =>
        kind == MarkdownUrlKind.Link && Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeMailto)
            ? url : null;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (TopLevel.GetTopLevel(this) is not null) Bind(DataContext as MessageViewModel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Bind(DataContext as MessageViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Bind(null);
        base.OnDetachedFromVisualTree(e);
    }

    void Bind(MessageViewModel? next)
    {
        if (ReferenceEquals(message, next)) return;
        if (message is not null)
        {
            message.Appended -= Append;
            message.PropertyChanged -= OnMessageChanged;
        }
        stream?.Complete();
        stream = null;
        message = next;
        if (next is null) return;
        viewer.Markdown = next.Text;
        if (!next.IsStreaming) return;
        stream = viewer.BeginStreaming();
        next.Appended += Append;
        next.PropertyChanged += OnMessageChanged;
    }

    void Append(string piece) => stream?.Append(piece);

    void OnMessageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MessageViewModel.IsStreaming) || message is not { IsStreaming: false }) return;
        stream?.Complete();
        stream = null;
    }
}
