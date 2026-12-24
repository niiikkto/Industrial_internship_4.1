using Npgsql;
using System.Text.Json;

public class Store(NpgsqlDataSource db)
{
    public static NpgsqlCommand Command(NpgsqlConnection conn, string sql, params object[] args)
    {
        var cmd = new NpgsqlCommand(sql, conn);
        foreach (var arg in args) cmd.Parameters.Add(new NpgsqlParameter { Value = arg });
        return cmd;
    }
    public async Task<object?> Scalar(string sql, params object[] args)
    {
        await using var conn = await db.OpenConnectionAsync();
        await using var cmd = Command(conn, sql, args);
        return await cmd.ExecuteScalarAsync();
    }
    public async Task<IResult> Rows(string sql, params object[] args)
        => Results.Text((string?)await Scalar($"select coalesce(json_agg(t),'[]')::text from ({sql}) t", args), "application/json");

    public static async Task<bool> Insert(NpgsqlConnection conn, Card c, string actor, string ip)
    {
        await using var cmd = Command(conn, """
            insert into cards(id,title,module,owner,status,priority,deadline,estimate,spent)
            values($1,$2,$3,$4,$5,$6,$7,$8,$9) on conflict do nothing
            """, c.Id, c.Title, c.Module, c.Owner, c.Status, c.Priority, c.Deadline, c.Estimate, c.Spent);
        if (await cmd.ExecuteNonQueryAsync() == 0) return false;
        await Command(conn, "insert into moves(card,current,author,ip) values($1,$2,$3,$4)", c.Id, c.Status, actor, ip).ExecuteNonQueryAsync();
        return true;
    }

    public async Task Import(Excel data, string ip, bool seed = false)
    {
        await using var conn = await db.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await Command(conn, "lock table imports in exclusive mode").ExecuteNonQueryAsync();
        if (seed && await Command(conn, "select 1 from imports limit 1").ExecuteScalarAsync() != null) return;
        int members = 0, cards = 0, phones = 0;
        foreach (var (id, m) in data.Members)
            members += await Command(conn, "insert into members values($1,$2,$3) on conflict do nothing", id, m.Name, m.Role).ExecuteNonQueryAsync();
        foreach (var c in data.Cards.Values)
            if (await Insert(conn, c, "Импорт", ip)) cards++;
        // Only the bundled workbook can bootstrap the phone list.
        if (seed) foreach (var (address, p) in data.Phones)
                phones += await Command(conn, "insert into access_list(ip,label,expires) values($1,$2,now()+make_interval(hours=>$3)) on conflict do nothing", address, p.Label, p.Hours).ExecuteNonQueryAsync();
        var duplicates = data.Duplicates + data.Members.Count - members + data.Cards.Count - cards;
        await Command(conn, "insert into imports(members,cards,phones,duplicates,errors) values($1,$2,$3,$4,$5::jsonb)",
            members, cards, phones, duplicates, JsonSerializer.Serialize(data.Errors)).ExecuteNonQueryAsync();
        await tx.CommitAsync();
    }
}
