namespace ThixLauncher.Core.Models;

/// <summary>Where the builds of an app are published.</summary>
public enum FeedKind
{
    /// <summary>
    /// One rolling release per channel ("release-channel", "nightly-channel") with a JSON manifest that names the package
    /// of every platform and its SHA-256 (ThixClip, ThixLauncher itself).
    /// </summary>
    ChannelManifest,

    /// <summary>
    /// One release per build: "v&lt;version&gt;" for release, a pre-release "nightly-…" for nightly (ThixNote). The package of a
    /// platform is found by the pattern of its file name; GitHub's digest of the file is its SHA-256.
    /// </summary>
    GitHubReleases,

    /// <summary>
    /// A personal app: the builds lie in a private repository, the store on thixapps.de names version, checksum, signature and a
    /// short-lived download address (<see cref="Business.CatalogService"/>, docs/PERSONAL-APPS.md).
    /// </summary>
    Store,
}

/// <summary>
/// An app of the Thix family the launcher installs, updates, removes and starts (the catalog: <see cref="Business.AppCatalog"/>).
/// Everything the launcher needs to know about an app is data here; the platforms do the rest the same way for every app.
/// </summary>
public sealed record ThixApp
{
    /// <summary>The key of the app ("thixclip"); used in settings, logs and the download folder.</summary>
    public required string Id { get; init; }

    /// <summary>The short name of the app on the website: its page is thixapps.de/apps/&lt;short name&gt; ("clip"). Lower-case letters only.</summary>
    public required string ShortName { get; init; }

    public required string Name { get; init; }

    /// <summary>One line: what it is ("Zwischenablage-Verlauf").</summary>
    public required string Tagline { get; init; }

    /// <summary>A few sentences for the detail page.</summary>
    public required string Description { get; init; }

    /// <summary>The icon of MatDesign's sprite that stands for the app where its logo is too big (filters, tray).</summary>
    public required string Icon { get; init; }

    /// <summary>owner/name of the GitHub repository that publishes the builds.</summary>
    public required string Repository { get; init; }

    public required FeedKind Feed { get; init; }

    /// <summary>The manifest of <see cref="FeedKind.ChannelManifest"/> ("thixclip-update.json").</summary>
    public string? ManifestFileName { get; init; }

    /// <summary>
    /// <see cref="FeedKind.GitHubReleases"/>: per platform key ("win-x64", "osx-arm64", "osx-x64") a regular expression for the
    /// file name of the package. A platform without a pattern has no package.
    /// </summary>
    public IReadOnlyDictionary<string, string> PackagePatterns { get; init; } = new Dictionary<string, string>();

    /// <summary>Windows: the program file in the install folder ("ThixClip.exe").</summary>
    public required string WindowsExecutable { get; init; }

    /// <summary>Windows: the name of the entry under ...\CurrentVersion\Uninstall (the app writes it, per user).</summary>
    public required string WindowsUninstallKey { get; init; }

    /// <summary>Windows Installer family of an MSI app. Its ProductCode can change with every release.</summary>
    public Guid? WindowsMsiUpgradeCode { get; init; }

    /// <summary>
    /// Windows: the arguments with which the app's setup installs or updates without a window ("--update"); null = the setup
    /// of the app opens and asks (the launcher waits until it is closed).
    /// </summary>
    public string? WindowsQuietInstallArguments { get; init; }

    /// <summary>macOS: the app bundle ("ThixClip.app") in /Applications or ~/Applications.</summary>
    public required string MacBundleName { get; init; }

    /// <summary>macOS: the bundle identifier; its LaunchAgent (autostart) goes with the app when it is removed.</summary>
    public string? MacBundleId { get; init; }

    /// <summary>
    /// The app as MatCloud knows it (an id of <c>MatCloud.Contract.CloudApps</c>: "clip"), or null for an app without the cloud. An app with one
    /// takes the sign-in of the launcher when the launcher installs it (<see cref="Business.CloudService.HandOffAsync"/>).
    /// </summary>
    public string? CloudApp { get; init; }

    /// <summary>
    /// The notable features of the app, in the order of <see cref="AppFeatures.All"/>: chips in the store and on its page, and in the
    /// catalog of the website. <see cref="AppFeature.Cloud"/> goes with <see cref="CloudApp"/> (a test holds the two together).
    /// </summary>
    public IReadOnlyList<AppFeature> Features { get; init; } = [];

    /// <summary>The repository folder containing the screenshots displayed in the store.</summary>
    public string ScreenshotFolder { get; init; } = Business.StoreService.ImagesFolder;

    /// <summary>
    /// The pictures of the app for the store, files in <see cref="ScreenshotFolder"/> (the light ones, "…-light.png"; in the
    /// dark theme the store asks for "…-dark.png" first). The first is the cover of its tile. Read by <see cref="Business.StoreService"/>.
    /// </summary>
    public IReadOnlyList<AppScreenshot> Screenshots { get; init; } = [];

    /// <summary>
    /// The SHA-256 of the logo of a personal app (<see cref="Business.CatalogService.LogoFile"/>), null for a built-in app (its logo is an
    /// asset) and for a personal app without one. Part of the value: a new logo makes a new entry.
    /// </summary>
    public string? LogoSha256 { get; init; }

    /// <summary>A personal app of the signed-in account (from the store on thixapps.de), not one of <see cref="Business.AppCatalog"/>.</summary>
    public bool IsPersonal => Feed == FeedKind.Store;

    /// <summary>The page of the project ("" for a personal app: its repository is private and its name never reaches the launcher).</summary>
    public string ProjectUrl => IsPersonal ? "" : $"https://github.com/{Repository}";

    /// <summary>True when the app installs and updates without asking on this system.</summary>
    public bool InstallsQuietly => !OperatingSystem.IsWindows() || WindowsMsiUpgradeCode.HasValue || WindowsQuietInstallArguments is not null;
}
