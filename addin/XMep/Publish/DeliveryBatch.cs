using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace XMEP.Issue
{
    internal sealed class DeliveryControl
    {
        readonly object gate = new object();
        bool cancelled, committed;

        internal bool Cancel()
        {
            lock (gate)
            {
                if (committed) return false;
                cancelled = true;
                return true;
            }
        }

        internal void Check()
        {
            lock (gate)
                if (cancelled) throw new OperationCanceledException("Đã hủy xuất bản vẽ.");
        }

        internal void Commit()
        {
            lock (gate)
            {
                Check();
                committed = true;
            }
        }
    }

    internal static class DeliveryBatch
    {
        static string Digest(string path)
        {
            using (var input = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(input));
        }

        internal static void Copy(string stage, string target, IEnumerable<string> files,
            Action checkpoint, Action verify, Action complete)
        {
            var pending = new List<(string temp, string path, string hash)>();
            var owned = new HashSet<string>();
            var published = 0;
            try
            {
                foreach (var leaf in files)
                {
                    checkpoint();
                    var src = Path.Combine(stage, leaf);
                    var dst = Path.Combine(target, leaf);
                    var folder = Path.GetDirectoryName(dst)!;
                    Directory.CreateDirectory(folder);
                    var temp = Path.Combine(folder, Path.GetRandomFileName());
                    using (var input = File.OpenRead(src))
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        owned.Add(temp);
                        input.CopyTo(output);
                    }
                    var hash = Digest(temp);
                    if (hash != Digest(src)) throw new IOException("Bản sao không khớp " + leaf);
                    pending.Add((temp, dst, hash));
                }
                foreach (var entry in pending)
                {
                    checkpoint();
                    File.Move(entry.temp, entry.path);
                    published++;
                    owned.Remove(entry.temp);
                }
                verify();
                complete();
            }
            catch (Exception error)
            {
                var failures = new List<Exception> { error };
                for (var i = published - 1; i >= 0; i--)
                {
                    var entry = pending[i];
                    try
                    {
                        if (!File.Exists(entry.path)) continue;
                        if (Digest(entry.path) != entry.hash)
                            throw new IOException("Giữ lại tệp đã thay đổi " + entry.path);
                        File.Delete(entry.path);
                    }
                    catch (Exception ex) { failures.Add(ex); }
                }
                foreach (var temp in owned)
                {
                    try { File.Delete(temp); }
                    catch (Exception ex) { failures.Add(ex); }
                }
                if (failures.Count > 1)
                    throw new AggregateException("Chưa thể thu hồi hết tệp. Kiểm tra thư mục xuất.", failures);
                throw;
            }
        }
    }
}
