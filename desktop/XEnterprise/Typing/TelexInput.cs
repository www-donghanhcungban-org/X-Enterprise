using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using XTyping;

namespace XEnterprise.Typing;

/// <summary>
/// Nối bộ ghép chữ của X-Typing vào một TextBox. Cùng cách xử lý với <c>Editor.cs</c> của X-Typing, thay
/// RichTextBox bằng TextBox của Avalonia. Chữ được sửa ngay trong ô nên không cần móc bàn phím hay gửi phím giả.
/// </summary>
internal sealed class TelexInput
{
    // Mọi ô nhập văn bản của ứng dụng dùng chung một bộ gõ, đặt một lần lúc khởi động.
    public static TypingService? Service { get; set; }

    public static readonly AttachedProperty<bool> EnabledProperty =
        AvaloniaProperty.RegisterAttached<TelexInput, TextBox, bool>("Enabled");
    static readonly AttachedProperty<TelexInput?> StateProperty =
        AvaloniaProperty.RegisterAttached<TelexInput, TextBox, TelexInput?>("State");
    public static bool GetEnabled(TextBox box) => box.GetValue(EnabledProperty);
    public static void SetEnabled(TextBox box, bool value) => box.SetValue(EnabledProperty, value);

    static TelexInput() => EnabledProperty.Changed.AddClassHandler<TextBox>((box, change) =>
    {
        if (change.GetNewValue<bool>() && box.GetValue(StateProperty) is null && Service is { } service)
            box.SetValue(StateProperty, new TelexInput(box, service));
    });

    readonly TextBox box;
    readonly TypingService service;
    readonly Session session;
    int expectedCaret = -1;

    TelexInput(TextBox box, TypingService service)
    {
        this.box = box;
        this.service = service;
        session = new Session(service.Engine);
        box.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        box.AddHandler(InputElement.TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
        box.AddHandler(InputElement.PointerPressedEvent, (_, _) => Forget(), RoutingStrategies.Tunnel);
        box.LostFocus += (_, _) => Forget();
        service.Changed += Forget;
        // Dịch vụ sống lâu hơn ô nhập, nên gỡ theo ô để không giữ ô đã bỏ.
        box.DetachedFromVisualTree += (_, _) => service.Changed -= Forget;
        box.AttachedToVisualTree += (_, _) => { service.Changed -= Forget; service.Changed += Forget; };
    }

    int Caret => box.CaretIndex;
    bool HasSelection => box.SelectionStart != box.SelectionEnd;

    void Forget()
    {
        expectedCaret = -1;
        session.Reset();
    }

    void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = service.Toggle();
            return;
        }
        if (!service.Active || box.IsReadOnly) return;
        if (e.Key == Key.F9 && e.KeyModifiers == KeyModifiers.None && session.Active && !HasSelection &&
            Caret == expectedCaret)
        {
            if (session.Toggle() is { } toggled) Change(toggled);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Back && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            e.Handled = Feed('\b');
            return;
        }
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0 ||
            e.Key is Key.Delete or Key.Enter or Key.Tab or Key.Escape or Key.Left or Key.Right or Key.Up or Key.Down
                or Key.Home or Key.End or Key.PageUp or Key.PageDown) Forget();
    }

    void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (!service.Active || box.IsReadOnly || string.IsNullOrEmpty(e.Text)) return;
        // Bộ gõ khác hoặc bảng emoji gửi cả cụm: để nguyên.
        if (e.Text.Length != 1) { Forget(); return; }
        e.Handled = Feed(e.Text[0]);
    }

    /// <summary>True khi đã tự sửa ô nhập, tức là phím gốc không được chèn thêm.</summary>
    bool Feed(char key)
    {
        if (expectedCaret != Caret || HasSelection) Forget();
        if (!session.Active && !session.Literally && !HasSelection &&
            "sfrxjzwaeod".Contains(char.ToLowerInvariant(key))) Reopen(key);
        Edit? edit;
        if (Bilingual.IsLatin(key)) edit = session.Letter(key, Alphabet.Unicode);
        else if (key == '\b') edit = session.Backspace();
        else if (char.IsAsciiDigit(key) || key is '@' or '_')
        {
            edit = session.Literal();
            edit.Insert += key;
        }
        else
        {
            edit = null;
            if (" ,.;:!?".Contains(key)) edit = session.Commit(key);
            else session.End();
        }
        if (edit is null || (edit.Remove == 0 && edit.Insert.Length == 1 && edit.Insert[0] == key))
        {
            // TextBox tự chèn hoặc xoá một ký tự, giữ nguyên hoàn tác và giới hạn độ dài của nó.
            expectedCaret = Caret + (key == '\b' ? -1 : 1);
            return false;
        }
        return Change(edit);
    }

    // Thêm dấu cho từ đã gõ xong nằm ngay trước con trỏ, dù từ đó đến từ đâu.
    void Reopen(char key)
    {
        string text = box.Text ?? "";
        int end = Caret, start = end;
        if (end > text.Length || (end < text.Length && char.IsLetterOrDigit(text[end]))) return;
        while (start > 0 && char.IsLetter(text[start - 1])) start--;
        if (start == end || (start > 0 && (char.IsDigit(text[start - 1]) || text[start - 1] is '_' or '@'))) return;
        if (session.Adopt(text[start..end], key)) expectedCaret = end;
    }

    bool Change(Edit edit)
    {
        int caret = Caret;
        if (edit.Remove > caret) { Forget(); return false; }
        if (edit.Remove > 0)
        {
            box.SelectionStart = caret - edit.Remove;
            box.SelectionEnd = caret;
        }
        box.SelectedText = edit.Insert;
        expectedCaret = caret - edit.Remove + edit.Insert.Length;
        box.CaretIndex = expectedCaret;
        return true;
    }
}
