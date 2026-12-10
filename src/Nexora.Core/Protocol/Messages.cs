using System.Text.Json;
using System.Text.Json.Serialization;
using Nexora.Core.Model;
using Nexora.Core.Online;

namespace Nexora.Core.Protocol;

/// <summary>
/// Every message on the church network. Small JSON text frames over a WebSocket:
/// commands travel, never pictures.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "t")]
// client -> server
[JsonDerivedType(typeof(Hello), "hello")]
[JsonDerivedType(typeof(Login), "login")]
[JsonDerivedType(typeof(Resume), "resume")]
[JsonDerivedType(typeof(Logout), "logout")]
[JsonDerivedType(typeof(OpenSections), "open")]
[JsonDerivedType(typeof(SendContent), "send")]
[JsonDerivedType(typeof(ClearContent), "clear")]
[JsonDerivedType(typeof(RouteCommand), "route")]
[JsonDerivedType(typeof(ScreenCommand), "screen")]
[JsonDerivedType(typeof(SaveUser), "saveUser")]
[JsonDerivedType(typeof(DeleteUser), "deleteUser")]
[JsonDerivedType(typeof(SaveBranding), "saveBranding")]
[JsonDerivedType(typeof(SaveScreens), "saveScreens")]
[JsonDerivedType(typeof(SaveScriptureTheme), "saveTheme")]
[JsonDerivedType(typeof(DeleteScriptureTheme), "deleteTheme")]
[JsonDerivedType(typeof(SaveScriptureSettings), "saveScripture")]
[JsonDerivedType(typeof(RemoveBible), "removeBible")]
[JsonDerivedType(typeof(Ping), "ping")]
[JsonDerivedType(typeof(SaveSongs), "saveSongs")]
[JsonDerivedType(typeof(DeleteSongs), "deleteSongs")]
[JsonDerivedType(typeof(SaveSongList), "saveSongList")]
[JsonDerivedType(typeof(SaveServiceOrder), "saveServiceOrder")]
[JsonDerivedType(typeof(SaveMacros), "saveMacros")]
[JsonDerivedType(typeof(RunMacro), "runMacro")]
[JsonDerivedType(typeof(SaveMidiTriggers), "saveMidiTriggers")]
[JsonDerivedType(typeof(SaveRemoteSettings), "saveRemoteSettings")]
[JsonDerivedType(typeof(RemoteSettingsInfo), "remoteSettingsInfo")]
[JsonDerivedType(typeof(SavePlanningCenter), "savePlanningCenter")]
[JsonDerivedType(typeof(AskPlanningCenter), "askPlanningCenter")]
[JsonDerivedType(typeof(ImportPlan), "importPlan")]
[JsonDerivedType(typeof(PlanningCenterInfo), "planningCenterInfo")]
[JsonDerivedType(typeof(GoToServiceItem), "goToServiceItem")]
[JsonDerivedType(typeof(LogSongUse), "logSongUse")]
[JsonDerivedType(typeof(SaveTheme), "saveTheme2")]
[JsonDerivedType(typeof(DeleteTheme), "deleteTheme2")]
[JsonDerivedType(typeof(SaveLyricsSettings), "saveLyrics")]
[JsonDerivedType(typeof(SaveAnnouncements), "saveAnnouncements")]
[JsonDerivedType(typeof(SavePeople), "savePeople")]
[JsonDerivedType(typeof(SaveCountdownPresets), "saveCountdowns")]
[JsonDerivedType(typeof(SaveStage), "saveStage")]
[JsonDerivedType(typeof(SaveMinisters), "saveMinisters")]
[JsonDerivedType(typeof(SetModes), "setModes")]
[JsonDerivedType(typeof(MediaCommand), "media")]
[JsonDerivedType(typeof(MediaPreload), "mediaPreload")]
[JsonDerivedType(typeof(SaveStream), "saveStream")]
[JsonDerivedType(typeof(PropCommand), "prop")]
[JsonDerivedType(typeof(AudienceMessage), "audienceMessage")]
[JsonDerivedType(typeof(SaveProps), "saveProps")]
[JsonDerivedType(typeof(SaveMessages), "saveMessages")]
[JsonDerivedType(typeof(SaveLooks), "saveLooks")]
[JsonDerivedType(typeof(SetLook), "setLook")]
[JsonDerivedType(typeof(BreakerCommand), "breaker")]
[JsonDerivedType(typeof(StingerCommand), "stinger")]
[JsonDerivedType(typeof(SaveBreakers), "saveBreakers")]
[JsonDerivedType(typeof(LayoutCommand), "layout")]
[JsonDerivedType(typeof(SaveLayouts), "saveLayouts")]
[JsonDerivedType(typeof(SaveDeck), "saveDeck")]
[JsonDerivedType(typeof(DeleteDeck), "deleteDeck")]
[JsonDerivedType(typeof(SaveMediaBin), "saveMediaBin")]
[JsonDerivedType(typeof(CameraCommand), "camera")]
[JsonDerivedType(typeof(EngineCommand), "engineCommand")]
[JsonDerivedType(typeof(EngineStatusMessage), "engineStatus")]
[JsonDerivedType(typeof(SaveBroadcastSettings), "saveBroadcast")]
[JsonDerivedType(typeof(EngineSettings), "engineSettings")]
[JsonDerivedType(typeof(SongsChanged), "songsChanged")]
// server -> client
[JsonDerivedType(typeof(Welcome), "welcome")]
[JsonDerivedType(typeof(Rejected), "rejected")]
[JsonDerivedType(typeof(PublicInfo), "info")]
[JsonDerivedType(typeof(LoginResult), "loginResult")]
[JsonDerivedType(typeof(SnapshotMessage), "snapshot")]
[JsonDerivedType(typeof(Notice), "notice")]
[JsonDerivedType(typeof(Pong), "pong")]
[JsonDerivedType(typeof(LibraryInfo), "library")]
public abstract record Message;

// ---------- client -> server ----------

public sealed record Hello(string PairingCode, string PcId, string PcName, ClientKind Kind, string AppVersion) : Message;

public sealed record Login(string UserId, string Pin) : Message;

/// <summary>Sent after a reconnect so the operator does not have to sign in again.</summary>
public sealed record Resume(string Token) : Message;

public sealed record Logout : Message;

public sealed record OpenSections(IReadOnlyList<SectionKind> Sections) : Message;

public sealed record SendContent(SectionKind Section, SlideContent Content) : Message;

public sealed record ClearContent(SectionKind Section) : Message;

public enum RouteAction { Pin, TakeDown, Unroute, Take, Forget }

public sealed record RouteCommand(string SourceKey, string ScreenId, RouteAction Action) : Message;

public enum ScreenAction { Logo, Black, ClearText, ClearAll, Normal, ClearMedia, ClearCamera, ClearOverlays, ClearProps, ClearMessages }

public sealed record ScreenCommand(string ScreenId, ScreenAction Action) : Message;

/// <summary>Create or update a user. Pin is null to keep the current PIN.</summary>
public sealed record SaveUser(UserInfo User, string? Pin) : Message;

public sealed record DeleteUser(string UserId) : Message;

public sealed record SaveBranding(Branding Branding) : Message;

public sealed record SaveScreens(IReadOnlyList<ScreenInfo> Screens) : Message;

/// <summary>Create or update a Scripture theme (admin or Scripture operator).</summary>
public sealed record SaveScriptureTheme(ScriptureTheme Theme) : Message;

public sealed record DeleteScriptureTheme(string ThemeId) : Message;

public sealed record SaveScriptureSettings(ScriptureSettings Settings) : Message;

/// <summary>Remove an imported translation from every PC (admin).</summary>
public sealed record RemoveBible(string Abbrev) : Message;

public sealed record Ping(long SentTicks) : Message;

// ---------- Phase 3 onwards ----------

/// <summary>Create or update songs (one from the editor, or many from an import).</summary>
public sealed record SaveSongs(IReadOnlyList<Song> Songs) : Message;

public sealed record DeleteSongs(IReadOnlyList<string> Ids) : Message;

/// <summary>The song list for a day, shared with every Lyrics terminal.</summary>
public sealed record SaveSongList(SongList List) : Message;

/// <summary>Saves the shared order of service (the current item is kept as sent).</summary>
public sealed record SaveServiceOrder(ServiceOrder Order) : Message;

/// <summary>The macros (Live Output operator or admin).</summary>
public sealed record SaveMacros(IReadOnlyList<Macro> Macros) : Message;

/// <summary>Runs a macro on the Live Output PC, with the rights of the person who asked.</summary>
public sealed record RunMacro(string MacroId) : Message;

public sealed record SaveMidiTriggers(IReadOnlyList<MidiTrigger> Triggers) : Message;

/// <summary>Admin: turn the web remote on or off, or set a new trigger key (empty: make one).</summary>
public sealed record SaveRemoteSettings(RemoteSettings Settings) : Message;

/// <summary>Moves the service to an item (null: back to the start). The PCs running its section load it.</summary>
public sealed record GoToServiceItem(string? Id) : Message;

/// <summary>A song went on screen: logged once per song per day for the CCLI report.</summary>
public sealed record LogSongUse(string SongId) : Message;

public enum ThemeKind { Scripture, Lyrics, Announcements }

public sealed record SaveTheme(ThemeKind Kind, ScriptureTheme Theme) : Message;

public sealed record DeleteTheme(ThemeKind Kind, string ThemeId) : Message;

public sealed record SaveLyricsSettings(LyricsSettings Settings) : Message;

public sealed record SaveAnnouncements(IReadOnlyList<AnnouncementSlide> Slides) : Message;

/// <summary>The people list for lower thirds, and who is ministering today.</summary>
public sealed record SavePeople(IReadOnlyList<Person> People, IReadOnlyList<string> Today, LowerThirdDefaults Defaults) : Message;

public sealed record SaveCountdownPresets(IReadOnlyList<CountdownPreset> Presets) : Message;

/// <summary>Today's list of ministers for the Minister Timer.</summary>
public sealed record SaveMinisters(IReadOnlyList<MinisterEntry> Ministers) : Message;

/// <summary>The Stage Monitor zones and the pastor's points for the day.</summary>
public sealed record SaveStage(StageLayout Layout, IReadOnlyList<string> SermonPoints) : Message;

/// <summary>Service mode, rehearsal mode and the booth message (Live Output operator).</summary>
public sealed record SetModes(LiveModes Modes) : Message;

/// <summary>The Live Output operator plays, pauses or stops a video or picture. Null stops it.</summary>
public sealed record MediaCommand(MediaPlay? Play) : Message;

/// <summary>Open this file in the output engine now, paused at the start, so Play is instant (null: let go).</summary>
/// <summary>
/// Open this file (or stream) on the output engine now, so Play is instant. The server adds the stream's details
/// from the media bin before passing it on.
/// </summary>
public sealed record MediaPreload(string? File, MediaInfo? Stream = null) : Message;

/// <summary>Adds a stream link to the media bin, or changes one (same <see cref="MediaInfo.File"/>).</summary>
public sealed record SaveStream(string? File, string Title, LiveLink Source, string? Folder) : Message;

/// <summary>The media bin (folders, titles, order) and today's playlist (files in order).</summary>
public sealed record SaveMediaBin(IReadOnlyList<MediaInfo> Items, IReadOnlyList<string> Playlist, IReadOnlyList<string>? RemovedFiles = null) : Message;

/// <summary>Puts a prop up on a screen, or takes it down.</summary>
public sealed record PropCommand(string ScreenId, string PropId, bool On) : Message;

/// <summary>Shows an audience message on a screen (null: takes it off).</summary>
public sealed record AudienceMessage(string ScreenId, MessageShow? Show) : Message;

/// <summary>The props library.</summary>
public sealed record SaveProps(IReadOnlyList<PropInfo> Props) : Message;

/// <summary>The audience message library.</summary>
public sealed record SaveMessages(IReadOnlyList<MessageTemplate> Messages) : Message;

/// <summary>The Looks (Normal is built in and not saved).</summary>
public sealed record SaveLooks(IReadOnlyList<Look> Looks) : Message;

/// <summary>Switches every screen to a Look (null or "normal": Normal).</summary>
public sealed record SetLook(string? LookId) : Message;

/// <summary>Puts a breaker up on a screen until the next send (null: takes the breaker down).</summary>
public sealed record BreakerCommand(string ScreenId, string? BreakerId) : Message;

/// <summary>Makes a see-through breaker the screen's transition for every send (null: no transition).</summary>
public sealed record StingerCommand(string ScreenId, string? BreakerId) : Message;

/// <summary>Puts a multi-view layout up on a screen, with a terminal in each box (null: back to one picture).</summary>
public sealed record LayoutCommand(string ScreenId, ScreenLayout? Layout) : Message;

/// <summary>The church's own layouts (made in the layout editor).</summary>
public sealed record SaveLayouts(IReadOnlyList<LayoutInfo> Layouts) : Message;

/// <summary>Presentations: saves one deck (new or changed) for every PC.</summary>
public sealed record SaveDeck(Deck Deck) : Message;

public sealed record DeleteDeck(string Id) : Message;

/// <summary>The breakers library.</summary>
public sealed record SaveBreakers(IReadOnlyList<BreakerInfo> Breakers) : Message;

/// <summary>The Live Output operator puts a camera straight on the camera layer. Null clears it.</summary>
public sealed record CameraCommand(CameraFeed? Feed) : Message;

public enum EngineAction { StartRecording, StopRecording, StartStream, StopStream, UpdateLinkReader }

/// <summary>Live Output control screen → output engine, through the server.</summary>
public sealed record EngineCommand(EngineAction Action, string? ServiceName = null) : Message;

/// <summary>Output engine → server: recording, streaming and health.</summary>
public sealed record EngineStatusMessage(EngineStatus Status) : Message;

public sealed record SaveBroadcastSettings(BroadcastSettings Settings) : Message;

/// <summary>Server → output engine only: where to record and where to stream.</summary>
public sealed record EngineSettings(BroadcastSettings Settings, StageLayout Stage) : Message;

/// <summary>Server → every PC: songs were saved or removed. Version lets a PC notice it missed one.</summary>
public sealed record SongsChanged(IReadOnlyList<Song> Saved, IReadOnlyList<string> Deleted, long Version) : Message;

// ---------- server -> client ----------

public sealed record Welcome(string ServerId, string ServerName, string ServerVersion, string ConnectionId) : Message;

public sealed record Rejected(string Reason) : Message;

/// <summary>What the sign-in screen needs: branding and the list of names.</summary>
public sealed record PublicInfo(string ServerName, Branding Branding, IReadOnlyList<UserInfo> Users) : Message;

public sealed record LoginResult(bool Ok, string? Error, UserInfo? User, string? Token) : Message;

public sealed record SnapshotMessage(LiveSnapshot Snapshot) : Message;

public sealed record Notice(string Text, bool IsError) : Message;

public sealed record Pong(long SentTicks) : Message;

/// <summary>
/// The shared library: Scripture themes and settings, plus the imported Bibles and media files
/// every PC keeps a copy of. Files are fetched over HTTP from <see cref="Wire.LibraryPath"/>.
/// </summary>
public sealed record LibraryInfo(
    IReadOnlyList<ScriptureTheme> Themes,
    ScriptureSettings Scripture,
    IReadOnlyList<LibraryFile> Bibles,
    IReadOnlyList<LibraryFile> Media,
    IReadOnlyList<ScriptureTheme>? LyricThemes = null,
    LyricsSettings? Lyrics = null,
    long SongsVersion = 0,
    SongList? SongList = null,
    IReadOnlyList<ScriptureTheme>? AnnouncementThemes = null,
    IReadOnlyList<AnnouncementSlide>? Announcements = null,
    IReadOnlyList<Person>? People = null,
    IReadOnlyList<string>? TodayPeople = null,
    LowerThirdDefaults? LowerThirds = null,
    IReadOnlyList<CountdownPreset>? CountdownPresets = null,
    StageLayout? Stage = null,
    IReadOnlyList<string>? SermonPoints = null,
    /// <summary>The NEXORA version the Live Output PC offers to every PC.</summary>
    string? OfferedVersion = null,
    bool StreamingConfigured = false,
    IReadOnlyList<MinisterEntry>? Ministers = null,
    /// <summary>Media &amp; Playback: every file on the Live Output PC, and today's playlist.</summary>
    IReadOnlyList<MediaInfo>? MediaBin = null,
    IReadOnlyList<string>? MediaPlaylist = null,
    IReadOnlyList<PropInfo>? Props = null,
    IReadOnlyList<MessageTemplate>? Messages = null,
    IReadOnlyList<Look>? Looks = null,
    ServiceOrder? Service = null,
    IReadOnlyList<Macro>? Macros = null,
    IReadOnlyList<MidiTrigger>? MidiTriggers = null,
    IReadOnlyList<BreakerInfo>? Breakers = null,
    IReadOnlyList<LayoutInfo>? Layouts = null,
    /// <summary>Presentations, newest first.</summary>
    IReadOnlyList<Deck>? Decks = null) : Message;

/// <summary>Server → admins only: the remote settings (the key lets anyone on the network run macros).</summary>
public sealed record RemoteSettingsInfo(RemoteSettings Settings, int Port) : Message;

/// <summary>Admin: the Planning Center personal access token, kept on the Live Output PC. Both empty signs out.</summary>
public sealed record SavePlanningCenter(string AppId, string Secret) : Message;

/// <summary>"status", "types" (service types) or "plans" (the next plans of <see cref="TypeId"/>).</summary>
public sealed record AskPlanningCenter(string What, string? TypeId = null) : Message;

/// <summary>Makes a Planning Center plan the service order, adding songs that are not in the library yet.</summary>
public sealed record ImportPlan(string TypeId, string PlanId, string Name) : Message;

/// <summary>Server → the PC that asked: the sign-in state, lists, a problem or what an import did.</summary>
public sealed record PlanningCenterInfo(
    bool Connected, string Hint = "",
    IReadOnlyList<PcoServiceType>? Types = null, string? TypeId = null, IReadOnlyList<PcoPlan>? Plans = null,
    string? Error = null, string? Done = null) : Message;

public static class Wire
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize(Message m) => JsonSerializer.Serialize(m, Options);

    public static Message? Deserialize(string json)
    {
        try { return JsonSerializer.Deserialize<Message>(json, Options); }
        catch (JsonException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    public const int DefaultPort = 7400;
    public const int DiscoveryPort = 7401;
    public const string Path = "/nexora";
    /// <summary>HTTP: GET /library/{bibles|media}/{name} (header X-Nexora-Code), POST with header X-Nexora-Token to upload.</summary>
    public const string LibraryPath = "/library";
    public const string CodeHeader = "X-Nexora-Code";
    public const string TokenHeader = "X-Nexora-Token";
    /// <summary>HTTP: GET /videos/{name} (header X-Nexora-Code) for media and thumbnails; POST with X-Nexora-Token to add a file.</summary>
    public const string VideosPath = "/videos";
}
