using ClosedXML.Excel;
using System.Globalization;
using System.Text.RegularExpressions;

public record Card(string Id, string Title, string Module, int Owner, string Status, string Priority,
    DateOnly Deadline, int Estimate, decimal Spent, int Version = 0)
{
    public static readonly string[] States = ["Backlog", "В работе", "На проверке", "Готово"];
    public static readonly string[] Priorities = ["Низкий", "Средний", "Высокий", "Критический"];
    public List<string> Check(IEnumerable<int> members)
    {
        List<string> errors = [];
        if (!Regex.IsMatch(Id ?? "", @"^T-[0-9]{1,9}\z")) errors.Add("ID вида T-107");
        if (string.IsNullOrWhiteSpace(Title) || Title.Length > 200) errors.Add("Требуется название до 200 символов");
        if (string.IsNullOrWhiteSpace(Module) || Module.Length > 60) errors.Add("Требуется модуль до 60 символов");
        if (!members.Contains(Owner)) errors.Add($"Неизвестный исполнитель {Owner}");
        if (!States.Contains(Status)) errors.Add($"Недопустимый статус «{Status}»");
        if (!Priorities.Contains(Priority)) errors.Add("Недопустимый приоритет");
        if (Deadline == default) errors.Add("Неверный дедлайн");
        if (Estimate <= 0) errors.Add("Оценка должна быть целым числом > 0");
        if (Spent < 0) errors.Add("Затраченное время должно быть числом ≥ 0");
        return errors;
    }
}

public class Excel
{
    public Dictionary<int, (string Name, string Role)> Members = new();
    public Dictionary<string, Card> Cards = new();
    public Dictionary<string, (string Label, int Hours)> Phones = new();
    public List<string> Errors = [];
    public int Duplicates;
    public static Excel Parse(Stream input)
    {
        using var book = new XLWorkbook(input);
        var data = new Excel();
        var ips = new HashSet<string>();
        foreach (var sheet in new[] { "Участники", "Задачи", "IP-доступ" })
        {
            var ws = book.Worksheet(sheet);
            var offset = ws.Row(4).FirstCellUsed()!.Address.ColumnNumber - 1;
            if (ws.Cell(4, 1 + offset).GetString() != (sheet == "IP-доступ" ? "IP-адрес" : "ID"))
                throw new FormatException("Не найдена шапка " + sheet);
            foreach (var r in ws.RowsUsed().Where(x => x.RowNumber() > 4))
            {
                string S(int i) => r.Cell(i + offset).GetString().Trim();
                int N(int i) => int.TryParse(S(i), out var n) ? n : 0;
                var id = S(1);
                if (sheet == "Задачи" && id.StartsWith("В файле есть")) continue;
                void Error(string s) => data.Errors.Add($"{sheet} · строка {r.RowNumber()} · {id}: {s}");
                if (sheet == "Участники")
                {
                    if (N(1) <= 0 || S(2) == "" || S(3) == "") Error("Проверьте ID, ФИО и роль");
                    else if (!data.Members.TryAdd(N(1), (S(2), S(3)))) data.Duplicates++;
                }
                else if (sheet == "IP-доступ")
                {
                    if (!Access.Valid(id)) Error("Неверный IPv4");
                    else if (!ips.Add(id)) Error("Повтор IP");
                    else if (S(2) == "Клиент")
                    {
                        if (N(5) is < 1 or > 720 || id.StartsWith("127.")) Error("Проверьте адрес и TTL (1–720 ч)");
                        else data.Phones.Add(id, (S(3), N(5)));
                    }
                    else if (S(2) is not ("Администратор" or "Запрещён")) Error("Неверная роль");
                }
                else
                {
                    var date = r.Cell(7 + offset).DataType == XLDataType.DateTime ? DateOnly.FromDateTime(r.Cell(7 + offset).GetDateTime())
                        : DateOnly.TryParseExact(S(7), "yyyy-MM-dd", out var d) ? d : default;
                    var spent = decimal.TryParse(S(9).Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var h) ? h : -1;
                    var c = new Card(id, S(2), S(3), N(4), S(5), S(6), date, N(8), spent);
                    var errors = c.Check(data.Members.Keys);
                    if (errors.Count > 0) Error(string.Join(", ", errors));
                    else if (!data.Cards.TryAdd(id, c)) data.Duplicates++;
                }
            }
        }
        return data;
    }
}

