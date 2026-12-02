namespace ThixLauncher.Core.Models;

/// <summary>
/// The newest build of an app in a channel for this system, as its feed names it; <see cref="Installer"/> is what its setup offers
/// (the block "installer" of its manifest, SETUP-08), null for a build without it and for single GitHub releases.
/// </summary>
public sealed record AppRelease(
    string AppId,
    AppVersion Version,
    string PackageFile,
    string DownloadUrl,
    string? Sha256,
    long? Size,
    DateTimeOffset? PublishedAt,
    string ReleasePage,
    InstallerConfig? Installer = null);

/// <summary>The filename and caption of a store picture in the app's screenshot folder.</summary>
public sealed record AppScreenshot(string File, string Caption);

/// <summary>A change of an app on GitHub (a commit of the branch of the channel): its first line, when, and its page.</summary>
public sealed record AppChange(string Title, DateTimeOffset Date, string Url);

/// <summary>An installation the launcher found on this computer (installed by the launcher or by hand).</summary>
public sealed record InstalledApp(
    string? VersionText,
    string Location,
    string? Executable,
    string? UninstallCommand = null,
    string? QuietUninstallCommand = null)
{
    public AppVersion? Version => AppVersion.Parse(VersionText);
}

/// <summary>What an app is doing on this computer right now.</summary>
public enum AppState
{
    /// <summary>Not installed; it can be installed when its feed has a package for this system.</summary>
    NotInstalled,

    /// <summary>Installed and up to date (or nothing newer is known).</summary>
    Installed,

    /// <summary>Installed, and its channel has a newer build.</summary>
    UpdateAvailable,

    Installing,
    Updating,
    Removing,
}

/// <summary>A step of an installation for the UI: what happens and how far the download is (0 … 1, null while unknown).</summary>
public sealed record AppProgress(string Step, double? Fraction = null);

/// <summary>Why the launcher shows an app: every built-in app is public; a personal one comes from the store for the signed-in account.</summary>
public enum AppAccess
{
    /// <summary>A built-in app of <see cref="Business.AppCatalog"/>.</summary>
    Public,

    /// <summary>A personal app in the catalog of the signed-in account (fresh or from the cache of that account).</summary>
    Granted,

    /// <summary>Installed, but the store's latest catalog of the signed-in account does not have it (or the store said app_not_available): no updates.</summary>
    NoLongerGranted,

    /// <summary>Installed, but nobody can tell right now (signed out, another account, cloud or store not reached): no updates.</summary>
    Unverified,
}

/// <summary>
/// An app with what the launcher knows about it: the installation, the newest build, the state, and – for a personal app – whether the
/// signed-in account may have it (<see cref="AppAccess"/>).
/// </summary>
public sealed record AppStatus(
    ThixApp App,
    InstalledApp? Installed,
    AppRelease? Latest,
    AppState State,
    string? FeedError = null,
    AppProgress? Progress = null,
    AppAccess Access = AppAccess.Public)
{
    public bool IsInstalled => Installed is not null;

    public bool IsBusy => State is AppState.Installing or AppState.Updating or AppState.Removing;

    public bool HasUpdate => State == AppState.UpdateAvailable;

    /// <summary>The app can be started: installed, its program file is known and nothing is being changed.</summary>
    public bool CanLaunch => Installed?.Executable is not null && !IsBusy;
}

public enum AppFilter
{
    All,
    Installed,
    Updates,
    NotInstalled,
}

public enum AppSort
{
    /// <summary>By name, A to Z.</summary>
    Name,

    /// <summary>What needs attention first: updates, then installed, then the rest.</summary>
    State,
}

/// <summary>The toolbar of the app list: search text, filter and sort order.</summary>
public sealed record AppQuery(string Search = "", AppFilter Filter = AppFilter.All, AppSort Sort = AppSort.Name);
