using System.Net;
using System.Text.Json;
using Daymark;
using Xunit;

public sealed class CalendarTests
{
    private const string ClientId = "8e2194aa-1ecd-4e68-88ae-4def197733a6";
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-04T12:00:00Z");

    [Theory]
    [InlineData("https://attacker.invalid/page")]
    [InlineData("http://graph.microsoft.com/page")]
    public async Task RejectsUntrustedPaginationWithoutSendingToken(string next)
    {
        var calls = 0;
        using var calendar = new OutlookCalendar(ClientId, new SignInHandler(request =>
        {
            calls++;
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("test-access-token", request.Headers.Authorization.Parameter);
            Assert.Contains("outlook.timezone=\"UTC\"", request.Headers.GetValues("Prefer").Single());
            Assert.Contains("startDateTime=", request.RequestUri!.Query);
            return Task.FromResult(Json(HttpStatusCode.OK, JsonSerializer.Serialize(new
            {
                value = Array.Empty<object>(),
                // Serialize nextLink separately below.
            }).Replace("}", ",\"@odata.nextLink\":\"" + next + "\"}")));
        }), new TestCalendarAuthentication());
        await Assert.ThrowsAsync<InvalidOperationException>(() => calendar.ReadAsync(Now, default));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData("consent_required")]
    [InlineData("AADSTS65001")]
    [InlineData("access_denied")]
    [InlineData("authorization_declined")]
    [InlineData("invalid_client")]
    [InlineData("unauthorized_client")]
    [InlineData("unknown")]
    public async Task GraphErrorsFailWithDiagnostics(string code)
    {
        using var calendar = new OutlookCalendar(ClientId, new SignInHandler(_ =>
            Task.FromResult(Json(HttpStatusCode.Forbidden,
                JsonSerializer.Serialize(new { error = new { code, message = "Test diagnostic" } })))),
            new TestCalendarAuthentication());
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => calendar.ReadAsync(Now, default));
        Assert.Contains(code, error.Message);
        Assert.Contains("Test diagnostic", error.Message);
    }

    [Fact]
    public async Task AuthenticationLifecycleAndCancellation()
    {
        var auth = new TestCalendarAuthentication();
        using var calendar = new OutlookCalendar(ClientId, new SignInHandler(_ =>
            throw new Xunit.Sdk.XunitException("No HTTP expected")), auth);
        Assert.False(await calendar.TryRestoreAsync(default));
        await calendar.SignInAsync(default);
        Assert.True(await calendar.TryRestoreAsync(default));
        await calendar.SignOutAsync(default);
        Assert.False(await calendar.TryRestoreAsync(default));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => calendar.ReadAsync(Now, cancel.Token));
        var native = new Microsoft365Authentication(ClientId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => native.GetAccessTokenAsync(default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => native.SignInAsync(cancel.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => native.TryRestoreAsync(cancel.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => native.SignOutAsync(cancel.Token));
        Assert.Contains("sign in", new CalendarSignInRequiredException().Message);
        Assert.Throws<ArgumentException>(() => new OutlookCalendar("invalid"));
        Assert.Equal(ClientId, Microsoft365Registration.ClientId);
    }

    [Fact]
    public async Task InvalidJsonAndTransportFailuresAreNotTreatedAsEmptyCalendar()
    {
        using var malformed = new OutlookCalendar(ClientId, new SignInHandler(_ =>
            Task.FromResult(Json(HttpStatusCode.OK, "not json"))), new TestCalendarAuthentication());
        await Assert.ThrowsAnyAsync<JsonException>(() => malformed.ReadAsync(Now, default));
        using var unavailable = new OutlookCalendar(ClientId, new SignInHandler(_ =>
            throw new HttpRequestException("offline")), new TestCalendarAuthentication());
        await Assert.ThrowsAsync<HttpRequestException>(() => unavailable.ReadAsync(Now, default));
    }

    [Theory]
    [InlineData("busy", "", 60, 1)]
    [InlineData("workingElsewhere", "Remote", 60, 0)]
    [InlineData("busy", "Zero", 0, 0)]
    [InlineData("busy", "Too long", 1500, 0)]
    public void ParsesMeetingDurationsAndFallbackTitles(string showAs, string subject, int minutes, int count)
    {
        using var page = JsonDocument.Parse(JsonSerializer.Serialize(new { value = new[] { new
        {
            id = "occurrence", subject, showAs, isCancelled = false, isAllDay = false,
            responseStatus = new { response = "accepted" },
            start = new { dateTime = Now.ToString("O") },
            end = new { dateTime = Now.AddMinutes(minutes).ToString("O") }
        } } }));
        var meetings = CalendarMeeting.Parse(page.RootElement);
        Assert.Equal(count, meetings.Count);
        if (count > 0) Assert.Equal("Meeting", meetings[0].Title);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body) };
}
