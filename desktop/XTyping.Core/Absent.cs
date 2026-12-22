namespace XTyping
{
    // Các kiểu mà lõi nhắc tới nhưng X-Typing khai báo trong tệp ta không chép: Journal.cs (nhật ký, gửi báo cáo) và
    // Agent.cs (hỏi AI bên ngoài). Ứng dụng này không ghi nhật ký gõ và không gửi chữ đang gõ đi đâu.
    internal abstract class Journal
    {
        public abstract void Fixed(string by, string from, string to, string before);
        public abstract void Undone();
    }

    internal sealed class Question
    {
        public int Start, Length;
        public string[] Options;
    }
}
