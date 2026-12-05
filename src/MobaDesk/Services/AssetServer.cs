using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MobaDesk.Services;

/// <summary>
/// Minimal loopback HTTP server for the static web assets (xterm.js, CodeMirror, fonts).
/// Native web views on Linux/macOS do not expose WebView2's virtual-host mapping and may
/// restrict file:// subresources, so both platforms load the UI from 127.0.0.1 instead.
/// Only files inside the assets directory are served and only over loopback.
/// </summary>
public sealed class AssetServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly string _root;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;

    private AssetServer(TcpListener listener, string root)
    {
        _listener = listener;
        _root = Path.GetFullPath(root);
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        BaseUrl = $"http://127.0.0.1:{port}";
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public string BaseUrl { get; }

    public static AssetServer Start(string assetsDirectory)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return new AssetServer(listener, assetsDirectory);
    }

    public string GetUrl(string relativePath) =>
        $"{BaseUrl}/{relativePath.TrimStart('/').Replace('\\', '/')}";

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _cts.CancelAsync();
            _listener.Stop();
            await _acceptLoop.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warn($"Asset server shutdown: {ex.Message}");
        }
        finally
        {
            _cts.Dispose();
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                return;
            }

            _ = HandleClientAsync(client);
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var requestLine = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(requestLine))
            {
                return;
            }

            // Drain the headers so the client can close cleanly.
            string? header;
            do
            {
                header = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
            } while (!string.IsNullOrEmpty(header));

            var parts = requestLine.Split(' ');
            if (parts.Length < 2)
            {
                await WriteStatusAsync(stream, "400 Bad Request", _cts.Token).ConfigureAwait(false);
                return;
            }

            var isHead = parts[0].Equals("HEAD", StringComparison.OrdinalIgnoreCase);
            if (!isHead && !parts[0].Equals("GET", StringComparison.OrdinalIgnoreCase))
            {
                await WriteStatusAsync(stream, "405 Method Not Allowed", _cts.Token).ConfigureAwait(false);
                return;
            }

            if (!TryResolve(parts[1], out var path))
            {
                await WriteStatusAsync(stream, "404 Not Found", _cts.Token).ConfigureAwait(false);
                return;
            }

            var body = await File.ReadAllBytesAsync(path, _cts.Token).ConfigureAwait(false);
            var contentType = ContentTypeFor(Path.GetExtension(path));

            var head = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 200 OK\r\n" +
                $"Content-Type: {contentType}\r\n" +
                $"Content-Length: {body.Length}\r\n" +
                "Cache-Control: no-store\r\n" +
                "Connection: close\r\n\r\n");
            await stream.WriteAsync(head, _cts.Token).ConfigureAwait(false);
            if (!isHead)
            {
                await stream.WriteAsync(body, _cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }
        catch (Exception ex)
        {
            Log.Warn($"Asset request failed: {ex.Message}");
        }
    }

    private bool TryResolve(string requestTarget, out string path)
    {
        path = string.Empty;
        var target = requestTarget;
        var query = target.IndexOf('?');
        if (query >= 0)
        {
            target = target[..query];
        }

        var relative = Uri.UnescapeDataString(target.TrimStart('/')).Replace('/', Path.DirectorySeparatorChar);
        if (relative.Length == 0)
        {
            relative = "terminal.html";
        }

        if (relative.Contains("..", StringComparison.Ordinal) || relative.Contains('\0'))
        {
            return false;
        }

        var full = Path.GetFullPath(Path.Combine(_root, relative));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(full, _root, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!File.Exists(full))
        {
            return false;
        }

        path = full;
        return true;
    }

    private static async Task WriteStatusAsync(Stream stream, string status, CancellationToken token)
    {
        var bytes = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
    }

    private static string ContentTypeFor(string extension) => extension.ToLowerInvariant() switch
    {
        ".html" or ".htm" => "text/html; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".ico" => "image/x-icon",
        ".woff" => "font/woff",
        ".woff2" => "font/woff2",
        ".ttf" => "font/ttf",
        ".otf" => "font/otf",
        ".txt" or ".md" => "text/plain; charset=utf-8",
        _ => "application/octet-stream"
    };
}
