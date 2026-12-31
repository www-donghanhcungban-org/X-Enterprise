using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.UI;

namespace XMEP {
 // Only the ExternalEvent handler may access the active Revit document.
 internal sealed class LocalBridge : IExternalEventHandler, IDisposable {
  const string Host = "127.0.0.1:8775";
  readonly HttpListener listener = new HttpListener();
  readonly byte[] secret = new byte[32];
  ExternalEvent signal;
  volatile bool stopped;
  Work pending;
  readonly BridgeWrite writer = new BridgeWrite();
  bool writable;
  internal void Changed(object sender, Autodesk.Revit.DB.Events.DocumentChangedEventArgs args) {
   writer.Invalidate();
   Rehearsal.Observe(args);
  }

  sealed class Work {
   public BridgeRequest Input;
   public WriteRequest Write;
   public readonly TaskCompletionSource<object> Done =
    new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
  }

  internal static LocalBridge TryStart() {
   var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "X-Enterprise", "MEP", "Bridge");
   if (!File.Exists(Path.Combine(root, "enabled"))) return null;
   var bridge = new LocalBridge();
   bridge.writable = File.Exists(Path.Combine(root, "write-enabled"));
   try {
    bridge.signal = ExternalEvent.Create(bridge);
    bridge.listener.Prefixes.Add("http://" + Host + "/");
    bridge.listener.Start();
    using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bridge.secret);
    bridge.sessionFile = Path.Combine(root, "session.key");
    File.WriteAllText(bridge.sessionFile, Convert.ToBase64String(bridge.secret), Encoding.ASCII);
    Task.Run(bridge.Listen);
    return bridge;
   } catch (Exception ex) {
    bridge.Dispose();
    System.Diagnostics.Trace.WriteLine("X-MEP bridge unavailable: " + ex.GetType().Name);
    return null;
   }
  }

  string sessionFile;
  public void Dispose() {
   stopped = true;
   try { if (sessionFile != null) File.Delete(sessionFile); }
   catch (IOException) { }
   catch (UnauthorizedAccessException) { }
   listener.Close();
   Interlocked.Exchange(ref pending, null)?.Done.TrySetCanceled();
   signal?.Dispose();
  }

  bool Authorized(string header) {
   if (header == null || header.Length != 51 || !header.StartsWith("Bearer ", StringComparison.Ordinal)) return false;
   byte[] received;
   try { received = Convert.FromBase64String(header.Substring(7)); }
   catch (FormatException) { return false; }
   if (received.Length != secret.Length) return false;
   int diff = 0;
   for (int i = 0; i < secret.Length; ++i) diff |= received[i] ^ secret[i];
   return diff == 0;
  }

  async Task Listen() {
   while (!stopped) {
    HttpListenerContext context;
    try { context = await listener.GetContextAsync().ConfigureAwait(false); }
    catch (Exception ex) when (ex is ObjectDisposedException || ex is HttpListenerException) { return; }
    try {
     var task = Serve(context);
     if (await Task.WhenAny(task, Task.Delay(115000)) != task) context.Response.Abort();
     else await task;
    } catch (Exception) {
     try { context.Response.Abort(); } catch (ObjectDisposedException) { }
    }
   }
  }

  async Task Serve(HttpListenerContext context) {
   var req = context.Request;
   using (var res = context.Response) {
    res.StatusCode = 400;
    if (req.Headers["Host"] != Host || req.Headers["Origin"] != null ||
        req.Headers.AllKeys.Any(k => k.StartsWith("Sec-Fetch-", StringComparison.OrdinalIgnoreCase)) ||
        !Authorized(req.Headers["Authorization"])) { res.StatusCode = 403; return; }
    if (req.HttpMethod == "GET" && req.RawUrl == "/tools") {
     var catalog = Encoding.UTF8.GetBytes(writable ?
      "{\"tools\":[{\"name\":\"XMEP_ExtendDuct\",\"writesModel\":true}," +
      "{\"name\":\"XMEP_CheckDuct\",\"writesModel\":true}," +
      "{\"name\":\"XMEP_CheckUndo\",\"writesModel\":true}]}" : "{\"tools\":[]}");
     res.StatusCode = 200;
     res.ContentType = "application/json";
     res.ContentLength64 = catalog.Length;
     await res.OutputStream.WriteAsync(catalog, 0, catalog.Length);
     return;
    }
    bool execute = req.RawUrl == "/execute";
    if (execute && !writable) { res.StatusCode = 403; return; }
    if (req.HttpMethod != "POST" || (!execute && req.RawUrl != "/query") || req.ContentType != "application/json" ||
        req.ContentLength64 < 1 || req.ContentLength64 > 2048) return;
    var bytes = new byte[(int)req.ContentLength64];
    for (int offset = 0; offset < bytes.Length;) {
     int n = await req.InputStream.ReadAsync(bytes, offset, bytes.Length - offset);
     if (n == 0) return;
     offset += n;
    }
    var work = new Work();
    try {
     using (var stream = new MemoryStream(bytes)) {
      if (execute) {
       work.Write = (WriteRequest)new DataContractJsonSerializer(typeof(WriteRequest)).ReadObject(stream);
       if (work.Write == null || !work.Write.Valid()) return;
      } else {
       work.Input = (BridgeRequest)new DataContractJsonSerializer(typeof(BridgeRequest)).ReadObject(stream);
       if (work.Input == null || !work.Input.Valid()) return;
      }
     }
    } catch (System.Runtime.Serialization.SerializationException) { return; }
    res.StatusCode = 503;
    if (stopped || Interlocked.CompareExchange(ref pending, work, null) != null) return;
    try {
     if (signal.Raise() != ExternalEventRequest.Accepted ||
         await Task.WhenAny(work.Done.Task, Task.Delay(execute ? 100000 : 25000)) != work.Done.Task) return;
     var result = await work.Done.Task;
     if (result == null) { res.StatusCode = 409; return; }
     using (var stream = new MemoryStream()) {
      new DataContractJsonSerializer(result.GetType()).WriteObject(stream, result);
      res.ContentType = "application/json";
      res.ContentLength64 = stream.Length;
      res.StatusCode = 200;
      await res.OutputStream.WriteAsync(stream.GetBuffer(), 0, (int)stream.Length);
     }
    } finally { Interlocked.CompareExchange(ref pending, null, work); }
   }
  }

  public string GetName() => "X-MEP Revit Bridge";
  public void Execute(UIApplication app) {
   var work = Interlocked.Exchange(ref pending, null);
   if (work == null || stopped) return;
   try {
    if (work.Write != null) work.Done.TrySetResult(writer.Run(app, work.Write));
    else work.Done.TrySetResult(BridgeRead.Run(app, work.Input));
   }
   catch (Exception) { work.Done.TrySetCanceled(); }
  }
 }
}
