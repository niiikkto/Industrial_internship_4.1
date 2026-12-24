using System.Net;
using System.Net.Sockets;

public class Access(RequestDelegate next, IConfiguration config)
{
    public static bool Valid(string? ip) => IPAddress.TryParse(ip, out var a)
        && a.AddressFamily == AddressFamily.InterNetwork && a.ToString() == ip;

    public static string Address(string peer, string? proxy, string? forwarded)
        => !string.IsNullOrEmpty(proxy) && peer == proxy
            ? Valid(forwarded) ? forwarded! : "invalid"
            : peer;

    public static bool ClientRoute(string method, string path) =>
        method == "GET" && (path is "/" or "/index.html" or "/app.js" or "/style.css" or "/api/board" or "/live")
        || method == "POST" && path == "/api/comments";

    public async Task InvokeAsync(HttpContext ctx, Store store)
    {
        var req = ctx.Request;
        var peer = ctx.Connection.RemoteIpAddress!;
        var remote = peer.IsIPv4MappedToIPv6 ? peer.MapToIPv4().ToString() : peer.ToString();
        var proxy = config["TrustedProxy"];
        var ip = Address(remote, proxy, req.Headers["X-Real-IP"]);
        var blocked = remote == proxy && req.Headers["X-Blocked"] == "1";
        var admin = !blocked && (ip == "127.0.0.1" || ip == "::1");
        var client = !blocked && !admin && await store.Scalar(
            "update access_list set seen=now() where ip=$1 and expires>now() returning 1", ip) != null;
        var role = admin ? "Администратор" : client ? "Клиент" : "Запрещён";
        var path = req.Path.Value ?? "";
        var action = blocked ? req.Headers["X-Original-Action"].ToString() : req.Method + " " + path;
        ctx.Items["ip"] = ip;
        ctx.Items["admin"] = admin;
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'none'; connect-src 'self' ws: wss:";
        try
        {
            bool write = req.Method is not ("GET" or "HEAD");
            if ((!admin && !(client && ClientRoute(req.Method, path))) ||
                (write && req.Headers["X-Board"] != "1") ||
                (req.Headers.TryGetValue("Origin", out var origin) && origin != $"{req.Scheme}://{req.Host}"))
            {
                ctx.Response.StatusCode = 403;
                await ctx.Response.WriteAsync($"Доступ запрещён / Access denied · IP {ip}");
                return;
            }
            await next(ctx);
        }
        catch (Exception) when (!ctx.Response.HasStarted)
        {
            ctx.Response.StatusCode = 500;
            throw;
        }
        finally
        {
            await store.Scalar("insert into audit(ip,role,action,result) values($1,$2,$3,$4)", ip, role, action, ctx.Response.StatusCode);
        }
    }
}
