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
    readonly Sentence sentence = new();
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
        sentence.Forget();
    }

    /// <summary>
    /// Kết thúc từ đang gõ trước khi ô bị đọc hay rời đi: từ không phải tiếng Việt trở lại phím gốc (kôl thành kool).
    /// </summary>
    public static void Settle(TextBox box) => box.GetValue(StateProperty)?.Settle();

    void Settle()
    {
        if (service.Active && !box.IsReadOnly && !HasSelection && Caret == expectedCaret &&
            session.Settle('\0', true) is { } settled) Change(settled);
        Forget();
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
        if (e.Key is Key.Enter or Key.Tab && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0)
        {
            Settle();
            return;
        }
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0 ||
            e.Key is Key.Delete or Key.Escape or Key.Left or Key.Right or Key.Up or Key.Down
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
    bool Feed(char typed)
    {
        char key = typed;
        if (expectedCaret != Caret || HasSelection)
        {
            Forget();
            string text = box.Text ?? "";
            int caret = Math.Min(Math.Min(box.SelectionStart, box.SelectionEnd), text.Length), from = Math.Max(0, caret - 40);
            // U+FFFF báo rằng phía trước còn chữ chưa đọc.
            sentence.Seed((from > 0 ? "\uFFFF" : "") + text[from..caret]);
        }
        if (!session.Active && !session.Literally && !HasSelection &&
            "sfrxjzwaeod".Contains(char.ToLowerInvariant(key))) Reopen(key);
        Edit? edit = null;
        bool active = session.Active;
        if (char.IsLetter(key))
        {
            // Ô một dòng là ô tìm kiếm hay tên, không phải câu văn.
            if (sentence.Letter(key, !active) && service.Engine.Capitals && box.AcceptsReturn && !session.Literally)
                key = char.ToUpperInvariant(key);
            if (sentence.Raised && session.Camel(key)) session.Lower();
            if (Bilingual.IsLatin(key)) edit = session.Letter(key, Alphabet.Unicode, sentence.Raised);
            else session.End();
        }
        else if (key == '\b')
        {
            edit = session.Backspace();
            sentence.Erase(active, session.Active || session.Stranded);
        }
        else
        {
            if (sentence.Unwanted(key, session.IsAddress)) session.Lower();
            sentence.Other(key);
            if (char.IsDigit(key) || key is '@' or '_')
            {
                edit = session.Literal();
                edit.Insert += key;
            }
            else if (" ,.;:!?".Contains(key)) edit = session.Commit(key);
            else
            {
                edit = session.Settle(key, true);
                if (edit is not null) edit.Insert += key;
            }
        }
        if (edit is null || (edit.Remove == 0 && edit.Insert.Length == 1 && edit.Insert[0] == typed))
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
