using MatCloud.Contract;
using MatCloud.Contract.Store;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Core.Business;

public enum CloudState
{
    /// <summary>Not signed in.</summary>
    Off,

    /// <summary>Signing in right now.</summary>
    Connecting,

    /// <summary>Signed in; the cloud answered the last time it was asked.</summary>
    Online,

    /// <summary>Signed in, but the cloud did not answer (the apps are installed anyway, without the hand-over).</summary>
    Offline,

    /// <summary>The cloud did not know the device any more (removed in the browser): signed out here too.</summary>
    SignedOut,
}

/// <summary>Where the connection to MatCloud stands (settings page, menu).</summary>
public sealed record CloudStatus(CloudState State, string Message)
{
    public bool IsConnected => State is CloudState.Online or CloudState.Offline;
}

/// <summary>
/// ThixLauncher at MatCloud (as the app "launcher"): signing in (in the browser or with a password) and out, and the one thing it is signed in for –
/// an app it installs is signed in too (<see cref="HandOffAsync"/>): before the app's setup runs, the launcher asks MatCloud for a sign-in of the
/// app and leaves it in <see cref="CloudHandoff"/>; the app takes it at its first start. Nothing here may hold up the apps: a cloud that does not
/// answer only means that the app signs in by itself.
/// </summary>
public static class CloudService
{
    private const string NotConnected = "Nicht verbunden";
    private static readonly TimeSpan HandoffTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan TicketTimeout = TimeSpan.FromSeconds(8);

    /// <summary>A ticket is used until this long before it ends (docs/PERSONAL-APPS.md §3.1).</summary>
    private static readonly TimeSpan TicketMargin = TimeSpan.FromSeconds(60);

    private static readonly object TicketGate = new();
    private static readonly SemaphoreSlim TicketRequests = new(1, 1);
    private static CloudStatus? _status;
    private static HeldTicket? _storeTicket;

    /// <summary>Raised when <see cref="Status"/> changes (any thread).</summary>
    public static event EventHandler<CloudStatus>? StatusChanged;

    public static CloudStatus Status => _status ??= Initial();

    public static bool IsConnected => SettingsService.Get().Cloud.IsConnected;

    /// <summary>"ThixLauncher/0.1.42-20261117 (Windows)": the cloud shows the version with the device.</summary>
    public static string UserAgent => AppInfo.UserAgent;

    /// <summary>Tests talk to a cloud in memory.</summary>
    internal static Func<HttpMessageHandler>? HandlerForTests { get; set; }

    /// <summary>
    /// Signs ThixLauncher in in the browser (every account, also one of MatIdentity): MatCloud answers a code, <paramref name="onCode"/> shows it,
    /// <paramref name="openAddress"/> opens the page where the person confirms it; this waits until it is confirmed, refused or expired. Returns false
    /// when <paramref name="cancellationToken"/> ended the wait.
    /// </summary>
    public static async Task<bool> ConnectInBrowserAsync(string serverUrl, string deviceName, Action<DeviceLinkStart> onCode, Action<string> openAddress,
        CancellationToken cancellationToken = default)
    {
        AccessPolicy.EnsureCloudAllowed();
        var url = NormalizeServerUrl(serverUrl);
        deviceName = CheckDeviceName(deviceName);
        if (IsConnected)
        {
            await DisconnectAsync();
        }

        SetStatus(new CloudStatus(CloudState.Connecting, "Warte auf die Bestätigung im Browser …"));
        DeviceLoginResponse login;
        try
        {
            using var client = Client(url, null);
            var start = await client.StartLinkAsync(new DeviceLinkRequest(deviceName, AppInfo.PlatformName, AppInfo.Version, CloudApps.Launcher), cancellationToken);
            onCode(start);
            openAddress(start.VerificationUrl);
            login = await client.WaitForLinkAsync(start, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SetStatus(new CloudStatus(CloudState.Off, NotConnected));
            return false;
        }
        catch (Exception exception) when (IsCloudProblem(exception) || exception is UriFormatException)
        {
            SetStatus(new CloudStatus(CloudState.Off, NotConnected));
            throw SignInFailed(exception, url);
        }

        Complete(url, login);
        return true;
    }

    /// <summary>Signs ThixLauncher in with the user name and password of a local account. The password is used once and never stored.</summary>
    public static async Task ConnectAsync(string serverUrl, string userName, string password, string deviceName, CancellationToken cancellationToken = default)
    {
        AccessPolicy.EnsureCloudAllowed();
        var url = NormalizeServerUrl(serverUrl);
        if (string.IsNullOrWhiteSpace(userName))
        {
            throw new BusinessException("Bitte den Benutzernamen angeben.", nameof(CloudSettings.UserName));
        }

        if (string.IsNullOrEmpty(password))
        {
            throw new BusinessException("Bitte das Passwort angeben.", "Password");
        }

        deviceName = CheckDeviceName(deviceName);
        if (IsConnected)
        {
            await DisconnectAsync();
        }

        SetStatus(new CloudStatus(CloudState.Connecting, "Verbinde …"));
        DeviceLoginResponse login;
        try
        {
            using var client = Client(url, null);
            login = await client.LoginAsync(new DeviceLoginRequest(userName.Trim(), password, deviceName, AppInfo.PlatformName, AppInfo.Version, CloudApps.Launcher),
                cancellationToken);
        }
        catch (CloudException exception) when (exception.IsUnauthorized)
        {
            SetStatus(new CloudStatus(CloudState.Off, NotConnected));
            throw new BusinessException("Benutzername oder Passwort stimmen nicht.", "Password");
        }
        catch (Exception exception) when (IsCloudProblem(exception) || exception is UriFormatException)
        {
            SetStatus(new CloudStatus(CloudState.Off, NotConnected));
            throw SignInFailed(exception, url);
        }

        Complete(url, login);
    }

    /// <summary>Signs ThixLauncher out (the cloud forgets the device). The apps it connected stay connected: each is a device of its own.</summary>
    public static async Task DisconnectAsync()
    {
        var cloud = SettingsService.Get().Cloud;
        if (cloud.IsConnected && ReadToken(cloud) is { } token)
        {
            try
            {
                using var client = Client(cloud.ServerUrl, token);
                await client.LogoutAsync(CancellationToken.None);
            }
            catch (Exception exception) when (IsCloudProblem(exception))
            {
                Log.Warning($"Logout at the cloud failed ({exception.Message}); signing out locally");
            }
        }

        Forget(cloud);
        SetStatus(new CloudStatus(CloudState.Off, NotConnected));
    }

    /// <summary>
    /// Asks the cloud whether it still knows this device (at start and after a channel change, in the background): a removed device signs out here
    /// too; a cloud that does not answer only changes the state.
    /// </summary>
    public static async Task CheckAsync(CancellationToken cancellationToken = default)
    {
        var cloud = SettingsService.Get().Cloud;
        if (!cloud.IsConnected || AccessPolicy.IsCloudDisabled)
        {
            SetStatus(Initial());
            return;
        }

        if (ReadToken(cloud) is not { } token)
        {
            SignedOut(cloud, "Der Zugang zur MatCloud fehlt – bitte neu anmelden.");
            return;
        }

        try
        {
            using var client = Client(cloud.ServerUrl, token);
            var account = await client.GetAccountAsync(cancellationToken);
            if (account.DisplayName != cloud.DisplayName || account.DeviceName != cloud.DeviceName)
            {
                SettingsService.UpdateCloud(current => current with { DisplayName = account.DisplayName, DeviceName = account.DeviceName });
            }

            SetStatus(new CloudStatus(CloudState.Online, "Verbunden"));
        }
        catch (CloudException exception) when (exception.IsUnauthorized)
        {
            SignedOut(cloud, "Dieser Computer wurde in der MatCloud abgemeldet – bitte neu anmelden.");
        }
        catch (Exception exception) when (IsCloudProblem(exception))
        {
            Log.Warning($"The cloud did not answer ({exception.Message})");
            SetStatus(new CloudStatus(CloudState.Offline, "Die MatCloud ist gerade nicht erreichbar."));
        }
    }

    /// <summary>
    /// Before ThixLauncher installs <paramref name="app"/>: asks MatCloud for a sign-in of the app on this computer and leaves it for the app's first
    /// start (<see cref="CloudHandoff"/>). Only when ThixLauncher is signed in, the user wants it (<see cref="AppSettings.ConnectInstalledApps"/>)
    /// and the app knows the cloud. Never throws and waits at most a few seconds: a cloud that does not answer, refuses (the app is switched off) or
    /// signed this device out leaves the app to sign in by itself. Returns the account the app is signed in for, or null.
    /// </summary>
    public static async Task<string?> HandOffAsync(ThixApp app, string appVersion, CancellationToken cancellationToken = default)
    {
        var settings = SettingsService.Get();
        var cloud = settings.Cloud;
        if (app.CloudApp is not { } cloudApp || !cloud.IsConnected || !settings.ConnectInstalledApps || AccessPolicy.IsCloudDisabled
            || ReadToken(cloud) is not { } token)
        {
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(HandoffTimeout);
        try
        {
            using var client = Client(cloud.ServerUrl, token);
            var start = await client.HandOffAsync(new DeviceHandoffRequest(cloudApp, appVersion), timeout.Token);
            CloudHandoff.Write(cloudApp, new DeviceHandoff(cloud.ServerUrl, start.PollToken, cloud.UserName,
                DateTimeOffset.UtcNow.AddSeconds(start.ExpiresInSeconds)));
            Log.Info($"Left a sign-in of the cloud for {app.Id}");
            SetStatus(new CloudStatus(CloudState.Online, "Verbunden"));
            return cloud.AccountText;
        }
        catch (CloudException exception) when (exception.IsUnauthorized)
        {
            SignedOut(cloud, "Dieser Computer wurde in der MatCloud abgemeldet – bitte neu anmelden.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsCloudProblem(exception) || exception is OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            Log.Warning($"No sign-in of the cloud for {app.Id} ({exception.Message}); it signs in by itself");
            if (exception is not CloudException)
            {
                SetStatus(new CloudStatus(CloudState.Offline, "Die MatCloud ist gerade nicht erreichbar."));
            }
        }

        return null;
    }

    /// <summary>
    /// A ticket of MatCloud for the store and its issuer (in memory only, reused until 60 s before it expires); null when not signed in,
    /// the cloud is switched off by policy, the cloud does not answer or refuses. Never throws except for cancellation. At most 8 s.
    /// </summary>
    public static async Task<StoreTicket?> StoreTicketAsync(CancellationToken ct = default) => (await RequestStoreTicketAsync(ct)).Ticket;

    /// <summary>
    /// <see cref="StoreTicketAsync"/> with the reason when there is none: <see cref="PersonalCatalogState.Off"/> (not signed in, signed out
    /// now), <see cref="PersonalCatalogState.NotSupported"/> (an older MatCloud answers 404, or it refuses with 400/403/503 – its message goes
    /// into the log) or <see cref="PersonalCatalogState.Unavailable"/> (no answer, 408, 429, another 5xx – <see cref="TicketRefusal"/>). The
    /// ticket is never logged and never written to disk.
    /// </summary>
    internal static async Task<StoreTicketAnswer> RequestStoreTicketAsync(CancellationToken ct)
    {
        // one request at a time: the releases of several personal apps asked at once share one ticket
        await TicketRequests.WaitAsync(ct);
        try
        {
            return await RequestStoreTicketOnceAsync(ct);
        }
        finally
        {
            TicketRequests.Release();
        }
    }

    private static async Task<StoreTicketAnswer> RequestStoreTicketOnceAsync(CancellationToken ct)
    {
        var cloud = SettingsService.Get().Cloud;
        if (!cloud.IsConnected || AccessPolicy.IsCloudDisabled)
        {
            return new StoreTicketAnswer(null, PersonalCatalogState.Off);
        }

        lock (TicketGate)
        {
            if (_storeTicket is { } held && held.ServerUrl == cloud.ServerUrl && held.DeviceId == cloud.DeviceId &&
                held.Ticket.ExpiresAt - TicketMargin > DateTimeOffset.UtcNow)
            {
                return new StoreTicketAnswer(held.Ticket, PersonalCatalogState.Ready);
            }
        }

        if (ReadToken(cloud) is not { } token)
        {
            SignedOut(cloud, "Der Zugang zur MatCloud fehlt – bitte neu anmelden.");
            return new StoreTicketAnswer(null, PersonalCatalogState.Off);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TicketTimeout);
        try
        {
            using var client = Client(cloud.ServerUrl, token);
            var ticket = await client.RequestStoreTicketAsync(new StoreTicketRequest(StoreContract.Audience), timeout.Token);
            if (ticket.Ticket is not { Length: > 0 and <= 4096 } || ticket.Issuer is not { Length: > 0 })
            {
                Log.Warning("The cloud answered a store ticket without ticket or issuer");
                return new StoreTicketAnswer(null, PersonalCatalogState.NotSupported);
            }

            lock (TicketGate)
            {
                _storeTicket = new HeldTicket(cloud.ServerUrl, cloud.DeviceId, ticket);
            }

            return new StoreTicketAnswer(ticket, PersonalCatalogState.Ready);
        }
        catch (CloudException exception) when (exception.IsUnauthorized)
        {
            SignedOut(cloud, "Dieser Computer wurde in der MatCloud abgemeldet – bitte neu anmelden.");
            return new StoreTicketAnswer(null, PersonalCatalogState.Off);
        }
        catch (CloudException exception)
        {
            Log.Warning($"The cloud gives no store ticket ({(int)exception.StatusCode}: {exception.Message})");
            return new StoreTicketAnswer(null, TicketRefusal(exception.StatusCode));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsCloudProblem(exception) || exception is OperationCanceledException)
        {
            Log.Warning($"No store ticket: the cloud did not answer ({exception.Message})");
            SetStatus(new CloudStatus(CloudState.Offline, "Die MatCloud ist gerade nicht erreichbar."));
            return new StoreTicketAnswer(null, PersonalCatalogState.Unavailable);
        }
    }

    /// <summary>
    /// What a refusal of the ticket route means (§7.4): 404 (an older MatCloud) and 400/403/503 (MatCloud refuses: another app, another
    /// audience, no public https address) are <see cref="PersonalCatalogState.NotSupported"/>; anything passing – 408, 429 (the limit of the
    /// route), any other 5xx of MatCloud or a proxy – is <see cref="PersonalCatalogState.Unavailable"/>, so the cached apps stay granted.
    /// </summary>
    internal static PersonalCatalogState TicketRefusal(System.Net.HttpStatusCode status) => (int)status switch
    {
        400 or 403 or 404 or 503 => PersonalCatalogState.NotSupported,
        _ => PersonalCatalogState.Unavailable,
    };

    /// <summary>Forgets the ticket held (after a 401 or a redirect of the store, at sign-out): the next call asks MatCloud for a new one.</summary>
    internal static void ForgetStoreTicket()
    {
        lock (TicketGate)
        {
            _storeTicket = null;
        }
    }

    /// <summary>The app was removed: a sign-in it never took goes too.</summary>
    public static void ForgetHandoff(ThixApp app)
    {
        if (app.CloudApp is { } cloudApp)
        {
            CloudHandoff.Remove(cloudApp);
        }
    }

    /// <summary>The address as it is stored: http(s) ("https://" when it is missing), no trailing slash.</summary>
    public static string NormalizeServerUrl(string serverUrl)
    {
        if (string.IsNullOrWhiteSpace(serverUrl))
        {
            throw new BusinessException("Bitte die Adresse der Cloud angeben.", nameof(CloudSettings.ServerUrl));
        }

        try
        {
            return MatCloudClient.NormalizeServerUrl(serverUrl);
        }
        catch (UriFormatException)
        {
            throw new BusinessException("Das ist keine gültige Adresse (z. B. https://cloud.example.com).", nameof(CloudSettings.ServerUrl));
        }
    }

    /// <summary>Forgets the state (tests, snapshots).</summary>
    internal static void ResetForTests(CloudStatus? status = null)
    {
        _status = status;
        ForgetStoreTicket();
    }

    private static CloudStatus Initial()
    {
        if (AccessPolicy.IsCloudDisabled)
        {
            return new CloudStatus(CloudState.Off, "Durch Richtlinie ausgeschaltet");
        }

        return SettingsService.Get().Cloud.IsConnected ? new CloudStatus(CloudState.Online, "Verbunden") : new CloudStatus(CloudState.Off, NotConnected);
    }

    private static void Complete(string url, DeviceLoginResponse login)
    {
        var protectedToken = TokenStore.Save(AccountKey(url, login.Account.UserName), login.Token);
        SettingsService.UpdateCloud(_ => new CloudSettings
        {
            ServerUrl = url,
            UserName = login.Account.UserName,
            DisplayName = login.Account.DisplayName,
            DeviceName = login.Account.DeviceName,
            DeviceId = login.DeviceId,
            ProtectedToken = protectedToken,
        });
        Log.Info($"Connected to {url} as device {login.DeviceId}");
        SetStatus(new CloudStatus(CloudState.Online, "Verbunden"));
    }

    private static void SignedOut(CloudSettings cloud, string message)
    {
        Log.Warning($"Cloud: signed out ({message})");
        Forget(cloud);
        SetStatus(new CloudStatus(CloudState.SignedOut, message));
    }

    private static void Forget(CloudSettings cloud)
    {
        ForgetStoreTicket();
        if (cloud.ServerUrl.Length > 0)
        {
            TokenStore.Delete(AccountKey(cloud.ServerUrl, cloud.UserName));
        }

        SettingsService.UpdateCloud(current => new CloudSettings { ServerUrl = current.ServerUrl, UserName = current.UserName, DeviceName = current.DeviceName });
    }

    private static string CheckDeviceName(string deviceName)
    {
        deviceName = string.IsNullOrWhiteSpace(deviceName) ? AppInfo.MachineName : deviceName.Trim();
        if (deviceName.Length > CloudContract.MaxDeviceNameLength)
        {
            throw new BusinessException($"Der Gerätename ist zu lang (höchstens {CloudContract.MaxDeviceNameLength} Zeichen).", nameof(CloudSettings.DeviceName));
        }

        return deviceName;
    }

    /// <summary>A failed sign-in for the person: the message of MatCloud at its field, or "not reachable" at the address.</summary>
    private static BusinessException SignInFailed(Exception exception, string url) => exception is CloudException cloudException
        ? new BusinessException(cloudException.Message, FieldOf(cloudException.Field))
        : new BusinessException($"Die MatCloud ist unter {url} nicht erreichbar.", nameof(CloudSettings.ServerUrl));

    /// <summary>A field MatCloud names ("deviceName") as the form here names it ("DeviceName"); the app itself has no field.</summary>
    private static string? FieldOf(string? field) =>
        string.IsNullOrEmpty(field) || field == "app" ? null : char.ToUpperInvariant(field[0]) + field[1..];

    private static bool IsCloudProblem(Exception exception) =>
        exception is CloudException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException;

    private static MatCloudClient Client(string url, string? token) => new(url, token, UserAgent, HandlerForTests?.Invoke());

    private static string? ReadToken(CloudSettings cloud) =>
        cloud.IsConnected ? TokenStore.Read(AccountKey(cloud.ServerUrl, cloud.UserName), cloud.ProtectedToken) : null;

    private static string AccountKey(string serverUrl, string userName) => $"{userName}@{serverUrl}";

    private static void SetStatus(CloudStatus status)
    {
        if (status == _status)
        {
            return;
        }

        _status = status;
        StatusChanged?.Invoke(null, status);
    }

    /// <summary>The ticket held for the store, with the sign-in it was asked for (a new sign-in is a new device and never takes it).</summary>
    private sealed record HeldTicket(string ServerUrl, long DeviceId, StoreTicket Ticket);
}

/// <summary>A ticket for the store, or why there is none (<see cref="PersonalCatalogState.Ready"/> when there is one) with a sentence for the settings page.</summary>
internal sealed record StoreTicketAnswer(StoreTicket? Ticket, PersonalCatalogState Problem, string? Message = null);
