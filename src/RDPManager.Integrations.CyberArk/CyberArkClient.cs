using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RDPManager.Integrations.CyberArk;

/// <summary>
/// CyberArk Identity sign-in in the system browser and the Privilege Cloud calls, the way CyberArk's own SDKs do it
/// (docs/CYBERARK.md §3). One instance is one user's sign-in; token and cookies live only here, in memory.
/// </summary>
public sealed class CyberArkClient : ICyberArkClient
{
    /// <summary>CyberArk's own limit for a sign-in.</summary>
    public static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan RenewBefore = TimeSpan.FromMinutes(2);
    private const int MaxAccountPages = 100;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    private readonly CookieContainer _cookies = new();
    private readonly TimeProvider _time;
    private readonly TimeSpan _pollInterval;
    private readonly SemaphoreSlim _renewing = new(1, 1);
    private Uri? _identityUrl;
    private SignedIn? _signedIn;
    private bool _disposed;

    /// <param name="tenant">The company's tenant.</param>
    /// <param name="handler">The network (tests pass a simulated CyberArk); null uses the system's, with its proxy and certificate checks.</param>
    /// <param name="time">The clock; null is the system clock.</param>
    /// <param name="pollInterval">How often to ask whether the browser sign-in is done.</param>
    public CyberArkClient(CyberArkTenant tenant, HttpMessageHandler? handler = null, TimeProvider? time = null, TimeSpan? pollInterval = null)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        Tenant = tenant;
        _time = time ?? TimeProvider.System;
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(1);
        _identityUrl = tenant.IdentityUrl;

        // Redirects are not followed: an answer can never send the token somewhere else. Cookies are kept here, per host.
        var network = handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(15) };
        _http = new HttpClient(new Guard(tenant, _cookies) { InnerHandler = network }) { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RDPManager", typeof(CyberArkClient).Assembly.GetName().Version?.ToString(3) ?? "1.0"));
    }

    public CyberArkTenant Tenant { get; }

    public string? SignedInUser => _signedIn?.User;

    public bool IsSignedIn => _signedIn is not null;

    public event EventHandler? SignedOut;

    public async Task<BrowserSignIn> StartSignInAsync(string userName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        ObjectDisposedException.ThrowIf(_disposed, this);
        ForgetSignIn();
        var identity = _identityUrl ?? await DiscoverIdentityAsync(cancellationToken);
        _identityUrl = identity;

        for (var redirects = 0; ; redirects++)
        {
            var body = new StartAuthentication(userName.Trim());
            var answer = await IdentityPostAsync<StartAuthenticationResult>(identity, "Security/StartAuthentication", body, cancellationToken);
            var result = answer.Result;

            // The user belongs to another pod: start again there (only on CyberArk's Identity hosts).
            if (result?.PodFqdn is { Length: > 0 } pod && result.IdpRedirectUrl is null && result.Challenges is not { Count: > 0 } && redirects == 0)
            {
                if (!Uri.TryCreate($"https://{pod}/", UriKind.Absolute, out var podUrl) || !CyberArkTenant.IsIdentityHost(podUrl))
                {
                    throw new CyberArkException(CyberArkProblem.NotAllowedHost, "Sign-in address outside CyberArk cloud blocked");
                }

                identity = _identityUrl = podUrl;
                continue;
            }

            if (!answer.Success || result is null)
            {
                throw Refused(answer, "Sign-in refused");
            }

            var address = result.IdpRedirectShortUrl ?? result.IdpRedirectUrl;
            if (string.IsNullOrEmpty(address) || string.IsNullOrEmpty(result.IdpLoginSessionId))
            {
                // Only a password (or codes typed into the app) is offered. The app never asks for those.
                throw new CyberArkException(
                    CyberArkProblem.BrowserSignInNotAvailable,
                    "Browser sign-in not available for this account");
            }

            if (!Uri.TryCreate(address, UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps)
            {
                throw new CyberArkException(CyberArkProblem.SignInFailed, "Insecure sign-in page blocked");
            }

            return new BrowserSignIn(page, userName.Trim())
            {
                LoginSessionId = result.IdpLoginSessionId,
                SessionId = result.SessionId ?? string.Empty,
                PinRequired = result.IdpOobAuthPinRequired,
                IdentityUrl = identity,
            };
        }
    }

    public async Task CompleteSignInAsync(BrowserSignIn signIn, Func<CancellationToken, Task<string?>> askPin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signIn);
        ArgumentNullException.ThrowIfNull(askPin);
        using var limit = new CancellationTokenSource(SignInTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        var cancellation = linked.Token;
        try
        {
            var done = signIn.PinRequired
                ? await AnswerPinAsync(signIn, askPin, cancellation)
                : await WaitForBrowserAsync(signIn, cancellation);
            Accept(signIn, done);
        }
        catch (OperationCanceledException)
        {
            await CleanupAsync(signIn);
            throw new CyberArkException(
                CyberArkProblem.SignInCancelled,
                limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested
                    ? "Sign-in timeout"
                    : "Sign-in cancelled");
        }
    }

    private async Task<IdpStatus> WaitForBrowserAsync(BrowserSignIn signIn, CancellationToken cancellation)
    {
        while (true)
        {
            await Task.Delay(_pollInterval, _time, cancellation);
            var answer = await IdentityPostAsync<IdpStatus>(signIn.IdentityUrl, "Security/OobAuthStatus", new { SessionId = signIn.LoginSessionId }, cancellation);
            if (!answer.Success || answer.Result is null)
            {
                throw Refused(answer, "Sign-in ended by CyberArk");
            }

            var status = answer.Result;
            if (status.State is "Success" or "LoginSuccess" && status.TokenOrAuth is { Length: > 0 })
            {
                return status;
            }

            if (status.State == "NotFound")
            {
                throw new CyberArkException(CyberArkProblem.SignInFailed, "Sign-in expired");
            }
        }
    }

    private async Task<IdpStatus> AnswerPinAsync(BrowserSignIn signIn, Func<CancellationToken, Task<string?>> askPin, CancellationToken cancellation)
    {
        var pin = await askPin(cancellation) ?? throw new OperationCanceledException();
        var body = new { SessionId = signIn.LoginSessionId, MechanismId = "OOBAUTHPIN", Action = "Answer", Answer = pin };
        var answer = await IdentityPostAsync<IdpStatus>(signIn.IdentityUrl, "Security/AdvanceAuthentication", body, cancellation);
        if (!answer.Success || answer.Result is not { Summary: "LoginSuccess", TokenOrAuth.Length: > 0 } status)
        {
            throw new CyberArkException(CyberArkProblem.SignInFailed, "PIN incorrect", answer.ErrorCode, answer.ErrorId);
        }

        return status;
    }

    /// <summary>The token must be for the person who signed in: someone else's finished sign-in is never taken over.</summary>
    private void Accept(BrowserSignIn signIn, IdpStatus status)
    {
        var token = status.TokenOrAuth!;
        var claims = JwtClaims.Read(token);
        var user = claims.UniqueName ?? status.User;
        if (user is null || !SameUser(user, signIn.UserName))
        {
            throw new CyberArkException(
                CyberArkProblem.SignInFailed,
                $"Wrong account in browser: {user ?? "unknown"}");
        }

        var now = _time.GetUtcNow();
        var expires = claims.Expires ?? now.AddSeconds(status.TokenLifetime is > 0 ? status.TokenLifetime : 3600);
        _signedIn = new SignedIn(user, token, status.RefreshToken, claims.TenantId, signIn.IdentityUrl, expires);
    }

    private static bool SameUser(string confirmed, string typed) =>
        string.Equals(confirmed, typed, StringComparison.OrdinalIgnoreCase)
        || (!typed.Contains('@', StringComparison.Ordinal) && confirmed.StartsWith(typed + "@", StringComparison.OrdinalIgnoreCase));

    private async Task CleanupAsync(BrowserSignIn signIn)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await IdentityPostAsync<JsonElement>(signIn.IdentityUrl, "Security/CleanupAuthentication", new { SessionId = signIn.SessionId }, timeout.Token);
        }
        catch (Exception ex) when (ex is CyberArkException or OperationCanceledException or HttpRequestException)
        {
            // Best effort: the sign-in expires at CyberArk by itself.
        }
    }

    public async Task SignOutAsync()
    {
        var signedIn = _signedIn;
        ForgetSignIn();
        if (signedIn is null || _disposed)
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(signedIn.IdentityUrl, "Security/Logout"));
            IdentityHeaders(request);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", signedIn.Token);
            using var _ = await _http.SendAsync(request, timeout.Token);
        }
        catch (Exception ex) when (ex is CyberArkException or OperationCanceledException or HttpRequestException)
        {
            // The token is gone here either way; it expires at CyberArk by itself.
        }
        finally
        {
            ClearCookies();
        }
    }

    public async Task<IReadOnlyList<CyberArkAccount>> GetAccountsAsync(CancellationToken cancellationToken)
    {
        var accounts = new List<CyberArkAccount>();
        var vault = new Uri(Tenant.PrivilegeCloudApi, "../"); // .../PasswordVault/
        Uri? next = new(Tenant.PrivilegeCloudApi, "Accounts?offset=0&limit=1000");
        for (var page = 0; next is not null && page < MaxAccountPages; page++)
        {
            var current = next;
            using var response = await ApiSendAsync(() => new HttpRequestMessage(HttpMethod.Get, current), cancellationToken);
            var list = await response.Content.ReadFromJsonAsync<AccountList>(Json, cancellationToken)
                       ?? throw new CyberArkException(CyberArkProblem.Failed, "No account list from CyberArk");
            accounts.AddRange(list.Value.Where(a => a.Id is { Length: > 0 }).Select(a => new CyberArkAccount(
                a.Id!, a.Name ?? a.Id!, a.Address ?? string.Empty, a.UserName, a.SafeName ?? string.Empty, a.PlatformId) 
            {
                Computers = ComputersOf(a.RemoteMachinesAccess),
                IsLimitedToComputers = a.RemoteMachinesAccess?.AccessRestrictedToRemoteMachines == true,
            }));
            next = string.IsNullOrEmpty(list.NextLink) ? null : new Uri(vault, list.NextLink);
        }

        return accounts;
    }

    /// <summary>"srv1;srv2" as documented, or a list as CyberArk's own SDK reads it.</summary>
    private static string[] ComputersOf(RemoteMachinesWire? access) => access?.RemoteMachines switch
    {
        { ValueKind: JsonValueKind.String } text => Split(text.GetString()!),
        { ValueKind: JsonValueKind.Array } list => [.. list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).SelectMany(e => Split(e.GetString()!))],
        _ => [],
    };

    private static string[] Split(string names) => names.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public async Task<PsmConnection> ConnectAsync(string accountId, string connectionComponent, string? reason, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionComponent);
        var address = new Uri(Tenant.PrivilegeCloudApi, $"Accounts/{Uri.EscapeDataString(accountId)}/PSMConnect");
        var body = new PsmConnectRequest(connectionComponent, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim());
        using var response = await ApiSendAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = JsonContent.Create(body, options: Json) };
                request.Headers.Accept.Clear();
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream")); // the RDP file
                return request;
            },
            cancellationToken);

        if (response.Content.Headers.ContentType?.MediaType == "application/json")
        {
            throw new CyberArkException(
                CyberArkProblem.Failed,
                "PSM set to HTML5 only, RDP file required");
        }

        // An .rdp file may be UTF-16 (with a byte order mark) or UTF-8.
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        try
        {
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var text = await reader.ReadToEndAsync(cancellationToken);
            return PsmConnection.Parse(text)
                   ?? throw new CyberArkException(CyberArkProblem.Failed, "Connection file without PSM server or ticket");
        }
        finally
        {
            Array.Clear(bytes); // holds the one-time ticket
        }
    }

    public async Task<InfrastructureAccessConnection> ConnectAsync(InfrastructureAccessTarget target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(target.Computer);
        var body = new AcquireRequest(new AcquireParameters(target.Computer, target.Domain, target.UserName, target.AccountId));
        using var response = await ApiSendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, new Uri(Tenant.InfrastructureAccessApi, "adb/sso/acquire")) { Content = JsonContent.Create(body, options: Json) },
            cancellationToken);
        AcquireAnswer? answer;
        try
        {
            answer = await response.Content.ReadFromJsonAsync<AcquireAnswer>(Json, cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new CyberArkException(CyberArkProblem.Failed, "Unexpected answer from CyberArk SIA", inner: ex);
        }

        var connection = answer?.Token?.Text is { } file ? InfrastructureAccessConnection.Parse(file) : null;
        return connection is null
            ? throw new CyberArkException(CyberArkProblem.Failed, "Connection file without gateway or token")
            : connection with { UserName = SecureAccessName.WithNetwork(connection.UserName, target.Network) };
    }

    /// <summary>Sends with the user's token; renews it first when it is about to run out, and once more after a 401.</summary>
    private async Task<HttpResponseMessage> ApiSendAsync(Func<HttpRequestMessage> create, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            var signedIn = await CurrentSignInAsync(forceRenew: attempt > 0, cancellationToken);
            using var request = create();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", signedIn.Token);
            if (request.Headers.Accept.Count == 0)
            {
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            }

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, cancellationToken);
            }
            catch (HttpRequestException ex)
            {
                throw Unreachable(ex);
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw Unreachable(ex);
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                response.Dispose();
                continue; // renew and try once more
            }

            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            using (response)
            {
                throw await ApiErrorAsync(response, cancellationToken);
            }
        }
    }

    private async Task<SignedIn> CurrentSignInAsync(bool forceRenew, CancellationToken cancellationToken)
    {
        var signedIn = _signedIn ?? throw new CyberArkException(CyberArkProblem.SignInRequired, "Not signed in to CyberArk");
        if (!forceRenew && signedIn.Expires - _time.GetUtcNow() > RenewBefore)
        {
            return signedIn;
        }

        await _renewing.WaitAsync(cancellationToken);
        try
        {
            if (!ReferenceEquals(signedIn, _signedIn))
            {
                return _signedIn ?? throw new CyberArkException(CyberArkProblem.SignInRequired, "CyberArk sign-in expired");
            }

            var renewed = await RenewAsync(signedIn, cancellationToken);
            if (renewed is null)
            {
                ForgetSignIn();
                SignedOut?.Invoke(this, EventArgs.Empty);
                throw new CyberArkException(CyberArkProblem.SignInRequired, "CyberArk sign-in expired");
            }

            _signedIn = renewed;
            return renewed;
        }
        finally
        {
            _renewing.Release();
        }
    }

    /// <summary>CyberArk's refresh: both cookies go in, new ones (the refresh token rotates) come back.</summary>
    private async Task<SignedIn?> RenewAsync(SignedIn signedIn, CancellationToken cancellationToken)
    {
        if (signedIn.RefreshToken is null || signedIn.TenantId is null)
        {
            return null;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(signedIn.IdentityUrl, "OAuth2/RefreshPlatformToken"));
        IdentityHeaders(request);
        request.Headers.Add("Cookie", $"refreshToken-{signedIn.TenantId}={signedIn.RefreshToken}; idToken-{signedIn.TenantId}={signedIn.Token}");
        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode || !response.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                return null;
            }

            string? token = null, refresh = null;
            foreach (var cookie in setCookies)
            {
                var pair = cookie.Split(';', 2)[0].Split('=', 2);
                if (pair.Length == 2 && pair[0].Trim() == $"idToken-{signedIn.TenantId}")
                {
                    token = pair[1].Trim();
                }
                else if (pair.Length == 2 && pair[0].Trim() == $"refreshToken-{signedIn.TenantId}")
                {
                    refresh = pair[1].Trim();
                }
            }

            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(refresh))
            {
                return null;
            }

            var claims = JwtClaims.Read(token);
            if (claims.UniqueName is { } user && !string.Equals(user, signedIn.User, StringComparison.OrdinalIgnoreCase))
            {
                return null; // never switch users silently
            }

            return signedIn with { Token = token, RefreshToken = refresh, Expires = claims.Expires ?? _time.GetUtcNow().AddHours(1) };
        }
        catch (HttpRequestException)
        {
            return signedIn.Expires > _time.GetUtcNow() ? signedIn : null; // offline for a moment: keep a token that still works
        }
    }

    /// <summary>Platform discovery: the Identity address of the tenant.</summary>
    private async Task<Uri> DiscoverIdentityAsync(CancellationToken cancellationToken)
    {
        var address = new Uri(PlatformDiscovery.Base, $"api/identity-endpoint/{Uri.EscapeDataString(Tenant.Subdomain)}");
        try
        {
            using var response = await _http.GetAsync(address, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new CyberArkException(CyberArkProblem.SignInFailed, $"Unknown tenant: {Tenant.Subdomain}");
            }

            response.EnsureSuccessStatusCode();
            var found = await response.Content.ReadFromJsonAsync<IdentityEndpoint>(Json, cancellationToken);
            var endpoint = found?.Endpoint is { Length: > 0 } e ? (e.Contains("://", StringComparison.Ordinal) ? e : $"https://{e}") : null;
            if (endpoint is null || !Uri.TryCreate(endpoint, UriKind.Absolute, out var identity) || !CyberArkTenant.IsIdentityHost(identity))
            {
                throw new CyberArkException(CyberArkProblem.NotAllowedHost, "Sign-in address outside CyberArk cloud blocked");
            }

            return new Uri($"https://{identity.Host}/");
        }
        catch (HttpRequestException ex)
        {
            throw Unreachable(ex);
        }
        catch (JsonException ex)
        {
            throw new CyberArkException(CyberArkProblem.Failed, "Unexpected answer from CyberArk tenant lookup", inner: ex);
        }
    }

    private async Task<IdentityAnswer<T>> IdentityPostAsync<T>(Uri identity, string path, object body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(identity, path)) { Content = JsonContent.Create(body, options: Json) };
        IdentityHeaders(request);
        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new CyberArkException(CyberArkProblem.SignInFailed, $"CyberArk sign-in: HTTP {(int)response.StatusCode}");
            }

            return await response.Content.ReadFromJsonAsync<IdentityAnswer<T>>(Json, cancellationToken)
                   ?? throw new CyberArkException(CyberArkProblem.SignInFailed, "No answer from CyberArk sign-in");
        }
        catch (HttpRequestException ex)
        {
            throw Unreachable(ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw Unreachable(ex);
        }
        catch (JsonException ex)
        {
            throw new CyberArkException(CyberArkProblem.SignInFailed, "Unexpected answer from CyberArk sign-in", inner: ex);
        }
    }

    /// <summary>The headers CyberArk's SDKs send to Identity; OobIdPAuth asks for the browser sign-in link.</summary>
    private static void IdentityHeaders(HttpRequestMessage request)
    {
        request.Headers.Add("X-IDAP-NATIVE-CLIENT", "true");
        request.Headers.Add("OobIdPAuth", "true");
    }

    private static CyberArkException Refused<T>(IdentityAnswer<T> answer, string what) =>
        new(CyberArkProblem.SignInFailed, string.IsNullOrWhiteSpace(answer.Message) ? $"{what}." : $"{what}: {answer.Message}", answer.ErrorCode, answer.ErrorId);

    private static CyberArkException Unreachable(Exception ex) =>
        new(CyberArkProblem.Unreachable, "CyberArk unreachable", inner: ex);

    private static async Task<CyberArkException> ApiErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        ApiError? error = null;
        try
        {
            error = await response.Content.ReadFromJsonAsync<ApiError>(Json, cancellationToken);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            // not JSON: the status code says enough
        }

        var code = error?.ErrorCode ?? error?.Code;
        var text = (error?.ErrorMessage ?? error?.Description ?? error?.Message ?? error?.ErrorDescription)?.Trim().TrimEnd('.');
        var correlation = response.Headers.TryGetValues("X-Correlation-Id", out var ids) ? ids.FirstOrDefault() : null;
        var problem = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => CyberArkProblem.SignInRequired,
            HttpStatusCode.Forbidden when Mentions(text, "reason") => CyberArkProblem.ReasonRequired,
            HttpStatusCode.Forbidden when Mentions(text, "ticket") || Mentions(text, "approv") || Mentions(text, "request") => CyberArkProblem.ApprovalRequired,
            HttpStatusCode.Forbidden => CyberArkProblem.NotEntitled,
            _ when Mentions(text, "reason") => CyberArkProblem.ReasonRequired,
            _ when Mentions(text, "ticket") || Mentions(text, "approv") => CyberArkProblem.ApprovalRequired,
            _ => CyberArkProblem.Failed,
        };
        var message = problem switch
        {
            CyberArkProblem.SignInRequired => "CyberArk sign-in expired",
            CyberArkProblem.NotEntitled => text ?? "No access to this account",
            _ => text ?? $"CyberArk: HTTP {(int)response.StatusCode}",
        };
        return new CyberArkException(problem, message, code, correlation);

        static bool Mentions(string? text, string word) => text?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;
    }

    private void ForgetSignIn()
    {
        _signedIn = null;
        ClearCookies();
    }

    private void ClearCookies()
    {
        foreach (Cookie cookie in _cookies.GetAllCookies())
        {
            cookie.Expired = true;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ForgetSignIn();
        _http.Dispose();
        _renewing.Dispose();
    }

    private sealed record SignedIn(string User, string Token, string? RefreshToken, string? TenantId, Uri IdentityUrl, DateTimeOffset Expires)
    {
        public override string ToString() => $"{User} (token: ***)";
    }

    /// <summary>Only the tenant's CyberArk hosts over HTTPS; anything else is stopped before a byte is sent.</summary>
    private sealed class Guard(CyberArkTenant tenant, CookieContainer cookies) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (!tenant.IsAllowedHost(uri))
            {
                throw new CyberArkException(CyberArkProblem.NotAllowedHost, $"Blocked address: {uri.Host}");
            }

            if (!request.Headers.Contains("Cookie") && cookies.GetCookieHeader(uri) is { Length: > 0 } header)
            {
                request.Headers.Add("Cookie", header);
            }

            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var cookie in setCookies)
                {
                    try
                    {
                        cookies.SetCookies(uri, cookie);
                    }
                    catch (CookieException)
                    {
                        // a cookie for another domain: ignored
                    }
                }
            }

            return response;
        }
    }

    // Wire shapes, from CyberArk's SDK source.

    private sealed record StartAuthentication(
        string User, string Version = "1.0", bool PlatformTokenResponse = true, string MfaRequestor = "DeviceAgent", string AssociatedEntityType = "API");

    private sealed record IdentityAnswer<T>(bool Success, T? Result, string? Message, string? ErrorCode, string? ErrorId);

    private sealed record StartAuthenticationResult(
        string? SessionId,
        string? IdpRedirectUrl,
        string? IdpRedirectShortUrl,
        string? IdpLoginSessionId,
        bool IdpOobAuthPinRequired,
        string? PodFqdn,
        IReadOnlyList<JsonElement>? Challenges);

    private sealed record IdpStatus(string? State, string? Summary, string? Token, string? Auth, string? RefreshToken, int TokenLifetime, string? User)
    {
        public string? TokenOrAuth => string.IsNullOrEmpty(Token) ? Auth : Token;
    }

    private sealed record IdentityEndpoint(string? Endpoint);

    private sealed record AccountList(IReadOnlyList<AccountWire> Value, string? NextLink);

    private sealed record AccountWire(string? Id, string? Name, string? Address, string? UserName, string? SafeName, string? PlatformId, RemoteMachinesWire? RemoteMachinesAccess);

    private sealed record RemoteMachinesWire(JsonElement? RemoteMachines, bool? AccessRestrictedToRemoteMachines);

    private sealed record PsmConnectRequest(string ConnectionComponent, [property: JsonPropertyName("reason")] string? Reason);

    private sealed record AcquireRequest(
        [property: JsonPropertyName("token_parameters")] AcquireParameters TokenParameters,
        [property: JsonPropertyName("token_type")] string TokenType = "rdp_file",
        [property: JsonPropertyName("service")] string Service = "DPA-RDP",
        [property: JsonPropertyName("token_response_format")] string TokenResponseFormat = "extended");

    private sealed record AcquireParameters(
        [property: JsonPropertyName("targetAddress")] string TargetAddress,
        [property: JsonPropertyName("targetDomain")] string? TargetDomain,
        [property: JsonPropertyName("targetUser")] string? TargetUser,
        [property: JsonPropertyName("vaultedAccountID")] string? VaultedAccountId);

    private sealed record AcquireAnswer(AcquireToken? Token);

    private sealed record AcquireToken(string? Text)
    {
        public override string ToString() => "***";
    }

    private sealed record ApiError(string? ErrorCode, string? ErrorMessage, string? Code, string? Message, string? Description, [property: JsonPropertyName("error_description")] string? ErrorDescription);
}
