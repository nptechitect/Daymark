using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;

namespace Daymark;

internal sealed class CalendarSignInRequiredException : InvalidOperationException
{
    public CalendarSignInRequiredException() : base("Microsoft needs you to sign in again. Choose Connect Microsoft 365 from the tray menu.") { }
}

internal interface ICalendarAuthentication
{
    Task SignInAsync(CancellationToken cancellation);
    Task<string> GetAccessTokenAsync(CancellationToken cancellation);
    Task<bool> TryRestoreAsync(CancellationToken cancellation);
    Task SignOutAsync(CancellationToken cancellation);
}

internal sealed class Microsoft365Authentication : ICalendarAuthentication
{
    internal static readonly string[] Scopes = ["https://graph.microsoft.com/Calendars.ReadBasic"];
    internal IPublicClientApplication Client { get; }
    private IAccount? account;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string cacheDirectory;
    private MsalCacheHelper? cacheHelper;

    public Microsoft365Authentication(string clientId, string? cacheDirectory = null)
    {
        this.cacheDirectory = cacheDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DailyLogger", "Authentication");
        Client = PublicClientApplicationBuilder.Create(clientId)
            .WithAuthority(Microsoft365Registration.Authority)
            .WithRedirectUri(Microsoft365Registration.RedirectUri)
            .Build();
    }

    public async Task SignInAsync(CancellationToken cancellation)
    {
        await gate.WaitAsync(cancellation);
        try
        {
            await InitializeCacheAsync();
            var result = await Client.AcquireTokenInteractive(Scopes)
                .WithUseEmbeddedWebView(false).WithPrompt(Prompt.SelectAccount)
                .ExecuteAsync(cancellation);
            account = result.Account;
            // Keep only the explicitly selected account for unambiguous startup restoration.
            foreach (var previous in await Client.GetAccountsAsync())
                if (previous.HomeAccountId.Identifier != account.HomeAccountId.Identifier)
                    await Client.RemoveAsync(previous);
        }
        catch (MsalException ex) { throw SignInError(ex); }
        finally { gate.Release(); }
    }

    private async Task InitializeCacheAsync()
    {
        if (cacheHelper is not null) return;
        try
        {
            if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Protected sign-in storage requires Windows.");
            var storage = new StorageCreationPropertiesBuilder($"msal-{Client.AppConfig.ClientId}.bin", cacheDirectory).Build();
            var helper = await MsalCacheHelper.CreateAsync(storage);
            helper.VerifyPersistence(); // Windows DPAPI; deliberately no plaintext fallback.
            helper.RegisterCache(Client.UserTokenCache);
            cacheHelper = helper;
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        { throw new InvalidOperationException("Daymark couldn't access Windows-protected sign-in storage. Your credentials were not saved in plaintext.", ex); }
    }

    public async Task<bool> TryRestoreAsync(CancellationToken cancellation)
    {
        await gate.WaitAsync(cancellation);
        try
        {
            await InitializeCacheAsync();
            var accounts = (await Client.GetAccountsAsync()).ToList();
            account = accounts.Count == 1 ? accounts[0] : null;
            return account is not null;
        }
        catch (MsalException ex) { throw SignInError(ex); }
        finally { gate.Release(); }
    }

    public async Task SignOutAsync(CancellationToken cancellation)
    {
        await gate.WaitAsync(cancellation);
        try
        {
            await InitializeCacheAsync();
            foreach (var saved in await Client.GetAccountsAsync()) await Client.RemoveAsync(saved);
            account = null;
        }
        catch (MsalException ex) { throw SignInError(ex); }
        finally { gate.Release(); }
    }

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellation)
    {
        await gate.WaitAsync(cancellation);
        try
        {
            if (account is null) throw new InvalidOperationException("Sign in to Microsoft 365 first.");
            return (await Client.AcquireTokenSilent(Scopes, account).ExecuteAsync(cancellation)).AccessToken;
        }
        catch (MsalUiRequiredException)
        { throw new CalendarSignInRequiredException(); }
        catch (MsalException ex) { throw SignInError(ex); }
        finally { gate.Release(); }
    }

    private static InvalidOperationException SignInError(MsalException ex) =>
        new($"Microsoft sign-in failed ({ex.ErrorCode}). {ex.Message}");
}

// MSAL persists tokens in Windows-protected storage. No client secret or password is used.
internal sealed class OutlookCalendar : IDisposable
{
    private readonly HttpClient http;
    private readonly ICalendarAuthentication authentication;
    public string ClientId { get; }

    public OutlookCalendar(string clientId, HttpMessageHandler? handler = null, ICalendarAuthentication? authentication = null)
    {
        ClientId = Microsoft365Registration.NormalizeClientId(clientId)
            ?? throw new ArgumentException("This build does not have Outlook sign-in configured. Contact the Daymark publisher for an updated build.");
        http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromSeconds(30);
        this.authentication = authentication ?? new Microsoft365Authentication(ClientId);
    }

    public Task SignInAsync(CancellationToken cancellation) => authentication.SignInAsync(cancellation);
    public Task<bool> TryRestoreAsync(CancellationToken cancellation) => authentication.TryRestoreAsync(cancellation);
    public Task SignOutAsync(CancellationToken cancellation) => authentication.SignOutAsync(cancellation);

    public async Task<List<CalendarMeeting>> ReadAsync(DateTimeOffset now, CancellationToken cancellation)
    {
        var accessToken = await authentication.GetAccessTokenAsync(cancellation);
        var url = "https://graph.microsoft.com/v1.0/me/calendarView?startDateTime=" +
            Uri.EscapeDataString(now.UtcDateTime.AddDays(-1).ToString("O")) + "&endDateTime=" +
            Uri.EscapeDataString(now.UtcDateTime.AddDays(2).ToString("O")) +
            "&$select=id,subject,start,end,isCancelled,isAllDay,responseStatus,showAs&$top=100";
        var meetings = new List<CalendarMeeting>();
        while (url is not null)
        {
            var uri = new Uri(url);
            if (uri.Scheme != "https" || uri.Host != "graph.microsoft.com")
                throw new InvalidOperationException("Unexpected calendar page address.");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.TryAddWithoutValidation("Prefer", "outlook.timezone=\"UTC\", IdType=\"ImmutableId\"");
            using var response = await http.SendAsync(request, cancellation);
            using var page = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
            EnsureSuccess(response, page.RootElement);
            meetings.AddRange(CalendarMeeting.Parse(page.RootElement));
            url = page.RootElement.TryGetProperty("@odata.nextLink", out var next) ? next.GetString() : null;
        }
        return meetings;
    }

    private static void EnsureSuccess(HttpResponseMessage response, JsonElement body)
    {
        if (response.IsSuccessStatusCode) return;
        // Do not expose tokens or full server payloads in UI or logs.
        var code = body.TryGetProperty("error", out var error)
            ? error.ValueKind == JsonValueKind.String ? error.GetString() : error.GetProperty("code").GetString()
            : response.StatusCode.ToString();
        var message = code switch
        {
            "consent_required" or "AADSTS65001" => "Your organization may need to approve Daymark. Ask your Microsoft 365 administrator, then try signing in again.",
            "access_denied" or "authorization_declined" => "Sign-in was declined or blocked by your organization. Ask your Microsoft 365 administrator if approval is needed.",
            "invalid_client" or "unauthorized_client" => "Outlook sign-in is unavailable in this build. Contact the Daymark publisher.",
            _ => "Try signing in again. If Microsoft says approval is required, contact your Microsoft 365 administrator."
        };
        var detail = body.TryGetProperty("error_description", out var description) ? description.GetString() :
            error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var graphMessage) ? graphMessage.GetString() : null;
        throw new InvalidOperationException($"Microsoft 365 request failed ({code}). {message}" +
            (string.IsNullOrWhiteSpace(detail) ? "" : "\n\nMicrosoft details: " + detail));
    }

    public void Dispose() { http.Dispose(); }
}
