using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DctLauncher;

/// <summary>Serves the bundled UI over loopback. WebKitGTK handles this more reliably than file:// URLs.</summary>
sealed class StaticFileServer : IDisposable
{
    readonly string _root;

    // Adapts the original WebView2 bridge used by App/ui/app.js to Photino's
    // window.external API. The shared frontend itself remains untouched.
    const string LinuxBridgeShim = """
<script>
(() => {
  if (window.chrome?.webview || !window.external?.sendMessage || !window.external?.receiveMessage) return;
  window.chrome = window.chrome || {};
  window.chrome.webview = {
    postMessage(message) { window.external.sendMessage(JSON.stringify(message)); },
    addEventListener(type, callback) {
      if (type !== "message") return;
      window.external.receiveMessage((raw) => {
        let data = raw;
        if (typeof raw === "string") { try { data = JSON.parse(raw); } catch { return; } }
        callback({ data });
      });
    },
    async postMessageWithAdditionalObjects(message, files) {
      const fail = (fileError) => window.external.sendMessage(JSON.stringify({ ...message, fileError }));
      if (!files || files.length !== 1) { fail("Drop one mod ZIP at a time."); return; }
      const file = files[0];
      if (file.size > 128 * 1024 * 1024) { fail("This ZIP is too large to import."); return; }
      try {
        const bytes = new Uint8Array(await file.arrayBuffer());
        let binary = "";
        for (let i = 0; i < bytes.length; i += 0x8000)
          binary += String.fromCharCode(...bytes.subarray(i, Math.min(i + 0x8000, bytes.length)));
        window.external.sendMessage(JSON.stringify({ ...message, fileName: file.name, fileData: btoa(binary) }));
      } catch { fail("The dropped ZIP could not be read."); }
    }
  };
})();
</script>
""";
    readonly HttpListener _listener = new();
    readonly CancellationTokenSource _stop = new();
    readonly SemaphoreSlim _requests = new(8, 8);
    readonly ConcurrentDictionary<string, byte[]> _assetCache = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<int, Task> _workers = new();
    int _nextWorkerId;
    long _cachedBytes;
    Task? _loop;

    public string BaseUrl { get; }

    public StaticFileServer(string root)
    {
        _root = Path.GetFullPath(root);
        if (!File.Exists(Path.Combine(_root, "index.html")))
            throw new FileNotFoundException("The launcher UI is missing.", Path.Combine(_root, "index.html"));

        using var socket = new TcpListener(System.Net.IPAddress.Loopback, 0);
        socket.Start();
        var port = ((System.Net.IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        BaseUrl = $"http://127.0.0.1:{port}/";
        _listener.Prefixes.Add(BaseUrl);
    }

    public void Start()
    {
        _listener.Start();
        _loop = Task.Run(Serve);
    }

    async Task Serve()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync().ConfigureAwait(false); }
            catch (HttpListenerException) when (_stop.IsCancellationRequested) { break; }
            catch (ObjectDisposedException) { break; }

            // This server only serves a small local UI. Bound concurrency to avoid
            // unbounded Task creation from local browser requests.
            if (!_requests.Wait(0))
            {
                try { context.Response.StatusCode = 503; context.Response.Close(); } catch { }
                continue;
            }
            var worker = Task.Run(async () =>
            {
                try { await Respond(context).ConfigureAwait(false); }
                finally { _requests.Release(); }
            });
            var workerId = Interlocked.Increment(ref _nextWorkerId);
            _workers[workerId] = worker;
            _ = worker.ContinueWith(completed => { _workers.TryRemove(workerId, out _); },
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    async Task Respond(HttpListenerContext context)
    {
        try
        {
            var request = context.Request;
            if (request.HttpMethod is not ("GET" or "HEAD") ||
                request.Url == null ||
                !IPAddress.TryParse(request.Url.Host, out var address) ||
                !IPAddress.IsLoopback(address))
            {
                context.Response.StatusCode = 400;
                context.Response.Close();
                return;
            }

            var raw = request.Url.AbsolutePath;
            string relative;
            try { relative = Uri.UnescapeDataString(raw.TrimStart('/')); }
            catch (UriFormatException) { context.Response.StatusCode = 400; context.Response.Close(); return; }
            if (relative.Length == 0) relative = "index.html";
            if (relative.Contains('\\') || relative.Contains('\0'))
            {
                context.Response.StatusCode = 400;
                context.Response.Close();
                return;
            }

            var file = Path.GetFullPath(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!LauncherDiagnostics.IsPathInside(_root, file) ||
                LauncherDiagnostics.HasSymlinkInPath(_root, file) ||
                !File.Exists(file))
            {
                context.Response.StatusCode = 404;
                context.Response.Close();
                return;
            }

            byte[] bytes;
            if (Path.GetFileName(file).Equals("index.html", StringComparison.Ordinal))
            {
                var html = await File.ReadAllTextAsync(file, _stop.Token).ConfigureAwait(false);
                var head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
                if (head < 0) throw new InvalidDataException("The shared launcher UI has no closing head tag.");
                html = html.Insert(head, LinuxBridgeShim + "\n<link rel=\"stylesheet\" href=\"linux-update-manager.css\">\n<link rel=\"stylesheet\" href=\"linux-proton-warning.css\">");
                const string sharedScript = "<script src=\"app.js\"></script>";
                var script = html.IndexOf(sharedScript, StringComparison.OrdinalIgnoreCase);
                if (script < 0) throw new InvalidDataException("The shared launcher UI has no app.js script tag.");
                html = html.Insert(script + sharedScript.Length, "\n<script src=\"linux-update-manager.js\"></script>\n<script src=\"linux-proton-warning.js\"></script>");
                bytes = Encoding.UTF8.GetBytes(html);
            }
            else
            {
                if (_assetCache.TryGetValue(file, out var cached)) bytes = cached;
                else
                {
                    var info = new FileInfo(file);
                    if (info.Length > 32 * 1024 * 1024)
                    {
                        context.Response.StatusCode = 413;
                        context.Response.Close();
                        return;
                    }
                    bytes = await File.ReadAllBytesAsync(file, _stop.Token).ConfigureAwait(false);
                    // The UI bundle is immutable for this process lifetime. Cache small
                    // assets to avoid repeated disk I/O, with a strict total memory budget.
                    if (bytes.Length <= 16 * 1024 * 1024 &&
                        Interlocked.Add(ref _cachedBytes, bytes.Length) <= 64L * 1024 * 1024)
                        _assetCache.TryAdd(file, bytes);
                    else if (bytes.Length <= 16 * 1024 * 1024)
                        Interlocked.Add(ref _cachedBytes, -bytes.Length);
                }
            }
            context.Response.StatusCode = 200;
            context.Response.ContentType = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".html" => "text/html; charset=utf-8",
                ".css" => "text/css; charset=utf-8",
                ".js" => "text/javascript; charset=utf-8",
                ".svg" => "image/svg+xml",
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".woff2" => "font/woff2",
                ".json" => "application/json; charset=utf-8",
                _ => "application/octet-stream",
            };
            context.Response.Headers[HttpResponseHeader.CacheControl] = "no-store";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Content-Security-Policy"] = "default-src 'self' 'unsafe-inline' data:; connect-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
            context.Response.ContentLength64 = bytes.Length;
            if (request.HttpMethod != "HEAD")
                await context.Response.OutputStream.WriteAsync(bytes, _stop.Token).ConfigureAwait(false);
            context.Response.Close();
        }
        catch (Exception e) when (e is IOException or HttpListenerException or OperationCanceledException or ObjectDisposedException or UnauthorizedAccessException)
        {
            LauncherDiagnostics.Log("http-server", e);
            try { context.Response.Abort(); } catch { }
        }
        catch (Exception e)
        {
            LauncherDiagnostics.Log("http-server-unexpected", e);
            try { context.Response.Abort(); } catch { }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Close();
        try { _loop?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        var workers = _workers.Values.ToArray();
        try { Task.WaitAll(workers, TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        _assetCache.Clear();
        if (workers.All(worker => worker.IsCompleted))
        {
            _requests.Dispose();
            _stop.Dispose();
        }
    }
}
