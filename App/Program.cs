using Microsoft.AspNetCore.SignalR;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var db = NpgsqlDataSource.Create(builder.Configuration["DB"] ?? throw new Exception("Set DB connection string"));
var store = new Store(db);
builder.Services.AddSingleton(store);
builder.Services.AddSignalR();
var app = builder.Build();
await store.Scalar(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema.sql")));
if (await store.Scalar("select 1 from imports limit 1") == null)
{
    using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "variant9.xlsx"));
    await store.Import(Excel.Parse(file), "127.0.0.1", true);
}
app.UseMiddleware<Access>();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapHub<BoardHub>("/live");
var hub = app.Services.GetRequiredService<IHubContext<BoardHub>>();
async Task<IResult> Changed()
{
    await hub.Clients.All.SendAsync("Reload");
    return Results.Ok();
}
string Ip(HttpContext ctx) => (string)ctx.Items["ip"]!;
app.MapGet("/api/board", async Task<IResult> (HttpContext ctx) => Results.Text((string)(await store.Scalar("""
    select json_build_object('admin',$1,'ip',$2,
    'members',(select json_agg(m order by id) from members m),
    'cards',coalesce((select json_agg(c order by id) from cards c where not deleted),'[]'),
    'comments',coalesce((select json_agg(t order by seq) from comments t join lateral
        (select 1 from cards where id=t.card and not deleted) visible on true),'[]'))::text
    """, ctx.Items["admin"]!, Ip(ctx)))!, "application/json"));

app.MapPost("/api/comments", async (Comment comment, HttpContext ctx) =>
{
    if (string.IsNullOrWhiteSpace(comment.Body) || comment.Body.Length > 1500) return Results.BadRequest("Проверьте текст");
    var author = (bool)ctx.Items["admin"]! ? "Администратор" : (string?)await store.Scalar("select label from access_list where ip=$1", Ip(ctx));
    if (author == null) return Results.StatusCode(403);
    if (await store.Scalar("insert into comments(card,author,body) select id,$2,$3 from cards where id=$1 and not deleted returning seq",
        comment.Card, author, comment.Body.Trim()) == null) return Results.NotFound();
    return await Changed();
});

app.MapPost("/api/cards", async (Card c, HttpContext ctx) =>
{
    var members = (int[]?)await store.Scalar("select array_agg(id) from members");
    var errors = c.Check(members ?? []);
    if (errors.Count > 0) return Results.BadRequest(string.Join(", ", errors));
    await using var conn = await db.OpenConnectionAsync();
    await using var tx = await conn.BeginTransactionAsync();
    if (c.Version == 0)
    {
        if (!await Store.Insert(conn, c, "Администратор", Ip(ctx))) return Results.Conflict("ID уже занят");
    }
    else
    {
        var old = (string?)await Store.Command(conn, "select status from cards where id=$1 and version=$2 and not deleted for update", c.Id, c.Version).ExecuteScalarAsync();
        if (old == null) return Results.Conflict("Карточка изменилась. Откройте её заново");
        await Store.Command(conn, """
            update cards set title=$2,module=$3,owner=$4,status=$5,priority=$6,deadline=$7,estimate=$8,spent=$9,version=version+1 where id=$1
            """, c.Id, c.Title, c.Module, c.Owner, c.Status, c.Priority, c.Deadline, c.Estimate, c.Spent).ExecuteNonQueryAsync();
        if (old != c.Status) await Store.Command(conn, "insert into moves(card,previous,current,author,ip) values($1,$2,$3,'Администратор',$4)",
            c.Id, old, c.Status, Ip(ctx)).ExecuteNonQueryAsync();
    }
    await tx.CommitAsync();
    return await Changed();
});
app.MapDelete("/api/cards/{id}/{version:int}", async (string id, int version, HttpContext ctx) =>
{
    var result = await store.Scalar("""
        with removed as (update cards set deleted=true where id=$1 and version=$2 and not deleted returning id,status)
        insert into moves(card,previous,author,ip) select id,status,'Администратор',$3 from removed returning seq
        """, id, version, Ip(ctx));
    return result == null ? Results.Conflict("Карточка изменилась") : await Changed();
});
app.MapGet("/api/moves", (string? q) => store.Rows("select * from moves where card ilike '%' || $1 || '%' order by seq desc", q ?? ""));
app.MapGet("/api/audit", (string? q, int? result) => store.Rows("""
    select * from audit where (ip like '%' || $1 || '%' or action ilike '%' || $1 || '%')
    and ($2=0 or result=$2) order by seq desc limit 500
    """, q ?? "", result ?? 0));
app.MapGet("/api/access", () => store.Rows("select *,expires>now() as active from access_list order by expires desc"));
app.MapPost("/api/access", async (Phone p) =>
{
    if (!Access.Valid(p.Ip) || p.Ip.StartsWith("127.") || p.Hours is < 1 or > 720 || string.IsNullOrWhiteSpace(p.Label) || p.Label.Length > 60)
        return Results.BadRequest("Нужны IPv4 телефона, имя и срок 1–720 часов");
    await store.Scalar("""
        insert into access_list(ip,label,expires) values($1,$2,now()+make_interval(hours=>$3))
        on conflict(ip) do update set label=excluded.label,expires=excluded.expires
        """, p.Ip, p.Label, p.Hours);
    return await Changed();
});
app.MapDelete("/api/access/{ip}", async (string ip) =>
{
    await store.Scalar("delete from access_list where ip=$1", ip);
    return await Changed();
});
app.MapGet("/api/imports", () => store.Rows("select * from imports order by seq desc"));
app.MapPost("/api/imports", async (HttpRequest req, HttpContext ctx) =>
{
    if (req.ContentLength is null or > 5242880 || !req.HasFormContentType) return Results.BadRequest("Нужен XLSX до 5 МБ");
    var file = (await req.ReadFormAsync()).Files.FirstOrDefault();
    if (file == null) return Results.BadRequest("Выберите XLSX");
    Excel parsed;
    try
    {
        using var stream = file.OpenReadStream();
        parsed = Excel.Parse(stream);
    }
    catch (Exception) { return Results.BadRequest("Не удалось прочитать XLSX. Проверьте листы и заголовки в строке 4."); }
    await store.Import(parsed, Ip(ctx));
    return await Changed();
});
await app.RunAsync();

public record Phone(string Ip, string Label, int Hours);
public record Comment(string Card, string Body);
public class BoardHub : Hub { }

