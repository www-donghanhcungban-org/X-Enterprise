namespace XTyping
{
    // Các kiểu mà lõi nhắc tới nhưng X-Typing khai báo trong tệp ta không chép: Journal.cs (nhật ký, gửi báo cáo) và
    // Agent.cs (hỏi AI bên ngoài). Ứng dụng này không ghi nhật ký gõ và không gửi chữ đang gõ đi đâu.
    internal abstract class Journal
    {
        internal const string Typing = "tu";
        public abstract void Fixed(System.Collections.Generic.IEnumerable<Slip> corrections);
        public abstract void Undone(long word, bool typing);
    }

    internal sealed class Slip
    {
        public long Word;
        public string By, From, To, Before;
        public bool Undone;
    }

    internal sealed class Question
    {
        public int Start, Length;
        public string[] Options;
    }
}
