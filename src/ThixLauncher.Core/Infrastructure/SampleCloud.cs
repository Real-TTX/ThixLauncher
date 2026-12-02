using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatCloud.Contract;
using MatCloud.Contract.Store;

namespace ThixLauncher.Core.Infrastructure;

/// <summary>
/// MatCloud in memory, for the tests, the self test and the snapshots (<see cref="Business.CloudService.HandlerForTests"/>): the sign-in with a
/// password (anna / anna-password) and in the browser (<see cref="ApproveLink"/> plays the person in the browser), the account, the sign-out, the
/// hand-over of the launcher to an app (<see cref="CloudContract.DeviceHandoff"/>, fetched with the poll like MatCloud does) and the ticket for the
/// store (<see cref="StoreContract.Ticket"/>: a really signed ES256 ticket, the store entry in <see cref="TrustedEntry"/>). Never used by the
/// real app.
/// </summary>
internal sealed class SampleCloud : HttpMessageHandler
{
    public const string Address = "https://cloud.example.com";
    public const string UserName = "anna";
    public const string Password = "anna-password";
    public const string DisplayName = "Anna Beispiel";
    public const string Code = "ACDE-FGHJ";

    /// <summary>The address of a self-run MatCloud the store does not know (<see cref="UntrustedIssuer"/>).</summary>
    public const string ForeignIssuer = "https://cloud.selbst-betrieben.example";

    private readonly object _gate = new();
    private readonly Dictionary<string, (string App, string DeviceName)> _devices = new();
    private readonly Dictionary<string, (string App, string DeviceName, bool Approved)> _links = new();
    private long _lastDeviceId = 100;
    private readonly ECDsa _ticketKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly ECDsa _foreignKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly string _installation = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    private int _ticketsIssued;

    /// <summary>False: every request fails as if the cloud were not reachable.</summary>
    public bool IsReachable { get; set; } = true;

    /// <summary>False: the route of the store ticket answers 404, like a MatCloud older than contract 1.16.0.</summary>
    public bool TicketsSupported { get; set; } = true;

    /// <summary>Set: the route of the store ticket answers with this status (429 of its limit, 502 of a proxy …) instead of a ticket.</summary>
    public HttpStatusCode? TicketFailure { get; set; }

    /// <summary>
    /// True: the tickets are signed with a second key and name another issuer (<see cref="ForeignIssuer"/>) – a self-run MatCloud the store does
    /// not trust.
    /// </summary>
    public bool UntrustedIssuer { get; set; }

    /// <summary>The id of the account at this cloud (the part after the colon of "sub"): another value is another account with the same user name.</summary>
    public long AccountId { get; set; } = 7;

    /// <summary>How long a ticket is valid (MatCloud: 300 s).</summary>
    public TimeSpan TicketLifetime { get; set; } = TimeSpan.FromSeconds(StoreContract.TicketLifetimeSeconds);

    /// <summary>How many tickets were issued.</summary>
    public int TicketsIssued => Volatile.Read(ref _ticketsIssued);

    /// <summary>The entry for the store (§4.3): this cloud's issuer with its public key, as the administration page of MatCloud shows it.</summary>
    public string TrustedEntry => EntryOf(Address, _ticketKey);

    /// <summary>The apps an administrator switched off: no sign-in, no hand-over.</summary>
    public HashSet<string> SwitchedOff { get; } = [];

    /// <summary>The apps the launcher handed its sign-in to, in order.</summary>
    public List<string> HandedOver { get; } = [];

    /// <summary>The devices signed in now (app, device name).</summary>
    public IReadOnlyList<(string App, string DeviceName)> Devices
    {
        get
        {
            lock (_gate)
            {
                return _devices.Values.ToList();
            }
        }
    }

    /// <summary>The person confirms every sign-in waiting in the browser.</summary>
    public void ApproveLink()
    {
        lock (_gate)
        {
            foreach (var token in _links.Keys.ToList())
            {
                _links[token] = _links[token] with { Approved = true };
            }
        }
    }

    /// <summary>The person removes every device of <paramref name="app"/> in the browser (its token answers 401 from now on).</summary>
    public void RemoveDevices(string app)
    {
        lock (_gate)
        {
            foreach (var token in _devices.Where(d => d.Value.App == app).Select(d => d.Key).ToList())
            {
                _devices.Remove(token);
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.Yield();
        if (!IsReachable)
        {
            throw new HttpRequestException("No such host is known. (cloud.example.com:443)");
        }

        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (_gate)
        {
            return path switch
            {
                CloudContract.DeviceLogin => Login(Read<DeviceLoginRequest>(body)),
                CloudContract.DeviceLink => StartLink(Read<DeviceLinkRequest>(body)),
                CloudContract.DeviceLinkPoll => Poll(Read<DeviceLinkPollRequest>(body)),
                CloudContract.DeviceLogout => Device(request) is { } token && _devices.Remove(token) ? new HttpResponseMessage(HttpStatusCode.NoContent) : Unauthorized(),
                CloudContract.Account => Device(request) is { } token ? Json(Account(_devices[token])) : Unauthorized(),
                CloudContract.DeviceHandoff => HandOff(Device(request), Read<DeviceHandoffRequest>(body)),
                StoreContract.Ticket when TicketsSupported && TicketFailure is { } failure => Error(failure, "Die Cloud antwortet gerade nicht."),
                StoreContract.Ticket when TicketsSupported => IssueStoreTicket(Device(request), Read<StoreTicketRequest>(body)),
                _ => Error(HttpStatusCode.NotFound, "Nicht gefunden."),
            };
        }
    }

    /// <summary>The entry for the store of an issuer and its key: {"issuer","keys":[JWK]} (the kid is the RFC 7638 thumbprint).</summary>
    public static string EntryOf(string issuer, ECDsa key)
    {
        var (kid, (x, y)) = ReleaseSignature.PublicKeyOf(key);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("issuer", issuer);
            writer.WriteStartArray("keys");
            writer.WriteStartObject();
            writer.WriteString("kty", "EC");
            writer.WriteString("crv", "P-256");
            writer.WriteString("x", x);
            writer.WriteString("y", y);
            writer.WriteString("kid", kid);
            writer.WriteString("use", "sig");
            writer.WriteString("alg", StoreContract.Algorithm);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// A compact JWS (ES256) like MatCloud writes it (§4.1): the header {"alg","kid","typ"} and the claims in their order, base64url without
    /// padding, the signature r‖s (IEEE P1363).
    /// </summary>
    public static string CreateTicket(ECDsa key, string issuer, string subject, string name, string userName, DateTimeOffset issuedAt, TimeSpan lifetime)
    {
        var kid = ReleaseSignature.PublicKeyOf(key).Key;
        var header = JsonText(writer =>
        {
            writer.WriteString("alg", StoreContract.Algorithm);
            writer.WriteString("kid", kid);
            writer.WriteString("typ", "JWT");
        });
        var payload = JsonText(writer =>
        {
            writer.WriteString("iss", issuer);
            writer.WriteString("aud", StoreContract.Audience);
            writer.WriteString("sub", subject);
            writer.WriteString("name", name);
            writer.WriteString("preferred_username", userName);
            writer.WriteNumber("iat", issuedAt.ToUnixTimeSeconds());
            writer.WriteNumber("exp", (issuedAt + lifetime).ToUnixTimeSeconds());
            writer.WriteString("jti", Guid.NewGuid().ToString("N"));
        });
        var signed = $"{ReleaseSignature.ToBase64Url(header)}.{ReleaseSignature.ToBase64Url(payload)}";
        var signature = key.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{signed}.{ReleaseSignature.ToBase64Url(signature)}";
    }

    /// <summary>A ticket for the store: only for a device of the launcher, only for the audience of the store.</summary>
    private HttpResponseMessage IssueStoreTicket(string? token, StoreTicketRequest? request)
    {
        if (token is null)
        {
            return Unauthorized();
        }

        if (_devices[token].App != CloudApps.Launcher)
        {
            return Error(HttpStatusCode.Forbidden, "Nur ThixLauncher holt Anmeldungen für den Store.");
        }

        if (request?.Audience != StoreContract.Audience)
        {
            return Error(HttpStatusCode.BadRequest, "Diesen Store kennt die MatCloud nicht.", "audience");
        }

        var issuer = UntrustedIssuer ? ForeignIssuer : Address;
        var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var ticket = CreateTicket(UntrustedIssuer ? _foreignKey : _ticketKey, issuer, $"{_installation}:{AccountId}", DisplayName, UserName, now, TicketLifetime);
        Interlocked.Increment(ref _ticketsIssued);
        return Json(new StoreTicket(ticket, now + TicketLifetime, issuer));
    }

    private static byte[] JsonText(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    private HttpResponseMessage Login(DeviceLoginRequest request)
    {
        if (!CloudApps.IsKnown(request.App) || SwitchedOff.Contains(request.App))
        {
            return Error(HttpStatusCode.Forbidden, $"{CloudApps.NameOf(request.App)} ist in dieser MatCloud ausgeschaltet.", "app");
        }

        return !string.Equals(request.UserName, UserName, StringComparison.OrdinalIgnoreCase) || request.Password != Password
            ? Error(HttpStatusCode.Unauthorized, "Benutzername oder Passwort stimmen nicht.", "password")
            : Json(NewDevice(request.App, request.DeviceName));
    }

    private HttpResponseMessage StartLink(DeviceLinkRequest request)
    {
        var token = Guid.NewGuid().ToString("D");
        _links[token] = (request.App, request.DeviceName, false);
        return Json(new DeviceLinkStart(Code, $"{Address}{CloudContract.ConnectPage}?code={Code}", token, 600, 1));
    }

    private HttpResponseMessage Poll(DeviceLinkPollRequest request)
    {
        if (!_links.TryGetValue(request.PollToken, out var link))
        {
            return Json(new DeviceLinkPollResponse(DeviceLinkState.Expired));
        }

        if (!link.Approved)
        {
            return Json(new DeviceLinkPollResponse(DeviceLinkState.Pending));
        }

        _links.Remove(request.PollToken);
        return Json(new DeviceLinkPollResponse(DeviceLinkState.Approved, NewDevice(link.App, link.DeviceName)));
    }

    private HttpResponseMessage HandOff(string? token, DeviceHandoffRequest request)
    {
        if (token is null)
        {
            return Unauthorized();
        }

        var launcher = _devices[token];
        if (launcher.App != CloudApps.Launcher)
        {
            return Error(HttpStatusCode.Forbidden, "Nur ThixLauncher gibt seine Anmeldung an andere Apps weiter.");
        }

        if (!CloudApps.IsKnown(request.App) || request.App == CloudApps.Launcher || SwitchedOff.Contains(request.App))
        {
            return Error(HttpStatusCode.BadRequest, $"{CloudApps.NameOf(request.App)} ist in dieser MatCloud ausgeschaltet.", "app");
        }

        var pollToken = Guid.NewGuid().ToString("D");
        _links[pollToken] = (request.App, launcher.DeviceName, true);
        HandedOver.Add(request.App);
        return Json(new DeviceHandoffStart(pollToken, 86400));
    }

    private DeviceLoginResponse NewDevice(string app, string deviceName)
    {
        var token = Guid.NewGuid().ToString("D");
        _devices[token] = (app, deviceName);
        // every sign-in is a new device with an id never used before (like MatCloud)
        return new DeviceLoginResponse(token, ++_lastDeviceId, Account((app, deviceName)));
    }

    private static AccountInfo Account((string App, string DeviceName) device) => new(UserName, DisplayName, device.DeviceName, device.App, "sample");

    private string? Device(HttpRequestMessage request)
    {
        var token = request.Headers.Authorization?.Parameter;
        return token is not null && _devices.ContainsKey(token) ? token : null;
    }

    private static T Read<T>(string? body) => JsonSerializer.Deserialize<T>(body ?? "null", CloudContract.Json)!;

    private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value, options: CloudContract.Json) };

    private static HttpResponseMessage Unauthorized() => Error(HttpStatusCode.Unauthorized, "Dieses Gerät ist nicht (mehr) angemeldet. Bitte in der App erneut anmelden.");

    private static HttpResponseMessage Error(HttpStatusCode status, string message, string? field = null) =>
        new(status) { Content = JsonContent.Create(new ApiError(message, field), options: CloudContract.Json) };
}
