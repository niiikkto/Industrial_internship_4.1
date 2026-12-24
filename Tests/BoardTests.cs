using Xunit;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

public class BoardTests
{
    static Excel Workbook()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "variant9.xlsx"));
        return Excel.Parse(stream);
    }

    [Fact]
    public void ReadsOriginalWorkbook()
    {
        var data = Workbook();
        Assert.Equal(28, data.Cards.Count);
        Assert.Equal(6, data.Members.Count);
        Assert.Equal(2, data.Phones.Count);
        Assert.Equal(2, data.Errors.Count);
        Assert.Equal("В работе", data.Cards["T-107"].Status);
    }
    [Fact]
    public void RejectsUnknownStatus()
        => Assert.Contains(Workbook().Errors, e => e.Contains("T-129") && e.Contains("Готово!"));
    [Fact]
    public void ReportsBothErrorsInOneRow()
        => Assert.Contains(Workbook().Errors, e => e.Contains("T-130") && e.Contains("99") && e.Contains("≥ 0"));
    [Fact]
    public void ChecksPriorityAndEstimate()
    {
        var c = Workbook().Cards["T-107"] with { Estimate = 0, Priority = "?" };
        Assert.Equal(2, c.Check([4]).Count);
    }
    [Theory]
    [InlineData("127.1", false)]
    [InlineData("192.168.4.25", true)]
    [InlineData("::1", false)]
    [InlineData("192.168.4.256", false)]
    public void StrictIpv4(string ip, bool valid) => Assert.Equal(valid, Access.Valid(ip));
    [Fact]
    public void IgnoresUntrustedHeader()
        => Assert.Equal("192.168.4.47", Access.Address("192.168.4.47", "172.29.109.10", "127.0.0.1"));
    [Fact]
    public void RejectsMultipleAddresses()
        => Assert.Equal("invalid", Access.Address("proxy", "proxy", "127.0.0.1, 10.1.1.1"));
    [Fact]
    public void CommentIsOnlyClientWrite()
    {
        Assert.True(Access.ClientRoute("POST", "/api/comments"));
        Assert.False(Access.ClientRoute("POST", "/api/cards"));
        Assert.False(Access.ClientRoute("GET", "/api/access"));
    }

    [Fact, Trait("Category", "Integration")]
    public async Task NginxAndDatabase()
    {
        using var client = new HttpClient();
        var board = await client.GetFromJsonAsync<JsonElement>("http://127.0.0.1:8090/api/board");
        Assert.True(board.GetProperty("admin").GetBoolean());
        Assert.True(board.GetProperty("cards").GetArrayLength() > 0);
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");
        client.DefaultRequestHeaders.Add("X-Real-IP", "127.0.0.1");
        var denied = await client.GetAsync("http://127.0.0.1:8091/api/audit");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }
}
