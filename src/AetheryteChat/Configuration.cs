using Dalamud.Configuration;
using Dalamud.Game.ClientState.Keys;
using TermGlossary = AetheryteChat.Translation.Glossary;

namespace AetheryteChat;

/// <summary>보내기 화면을 어디에 둘지</summary>
public enum SendPanelPlacement
{
    /// <summary>받은 채팅 아래 (한 화면에서 받기·보내기)</summary>
    BelowChat,

    /// <summary>별도 창 (따로 옮기고 크기를 정할 수 있다)</summary>
    SeparateWindow,
}

/// <summary>
/// 받은 채팅 창의 탭 하나. 탭마다 보일 채널을 따로 고른다 (번역 여부는 '번역할 채널' 이 정하고, 탭은 보이기만 거른다)
/// </summary>
[Serializable]
public sealed class ChatTab
{
    /// <summary>탭 ID — 이름을 바꿔도 탭 선택이 풀리지 않게 이름과 따로 둔다</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "채팅";

    /// <summary>이 탭에서 숨길 채널 묶음. 끈 것만 적어, 나중에 묶음이 늘어도 새 묶음은 기본으로 보인다</summary>
    public HashSet<TranslateChannelGroup> HiddenChannels { get; set; } = [];

    /// <summary>이 채널의 줄을 이 탭에 보일지</summary>
    internal bool Shows(Dalamud.Game.Text.XivChatType channel) =>
        TranslateChannels.GroupFor(channel) is { } group && !HiddenChannels.Contains(group);
}

/// <summary>받은 채팅에 보낸 사람 이름을 어떻게 보일지 (게임의 이름 표시 설정과 같은 네 가지)</summary>
public enum SenderNameStyle
{
    /// <summary>Taro Yamada</summary>
    Full,

    /// <summary>Taro Y.</summary>
    SurnameAbbreviated,

    /// <summary>T. Yamada</summary>
    ForenameAbbreviated,

    /// <summary>T. Y.</summary>
    Initials,
}

public enum TranslationEngine
{
    Claude,
    Codex,
    Papago,
    Ollama,
}

/// <summary>
/// 플러그인 설정. Dalamud 가 %APPDATA%\XIVLauncher\pluginConfigs\AetheryteChat.json 에 저장한다 (저장소에는 들어가지 않음).
/// </summary>
[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;

    /// <summary>
    /// 창 배경만의 불투명도(0~1). null 이면 Dalamud 스타일 기본값.
    /// Dalamud 제목줄 메뉴의 불투명도는 글자까지 흐리게 하므로 따로 둔다.
    /// </summary>
    public float? BackgroundOpacity { get; set; }

    /// <summary>
    /// 이 창 배경의 색(RGB 0~1). null 이면 스타일의 배경색. 투명도는 <see cref="BackgroundOpacity"/> 가 맡는다.
    /// Dalamud 스타일에는 저장되지 않고 이 플러그인 창에만 적용된다
    /// </summary>
    public System.Numerics.Vector3? BackgroundColor { get; set; }

    /// <summary>이 창에만 적용하는 컨트롤 색 (묶음마다 기본색 RGB). 없는 묶음은 스타일 색을 따른다</summary>
    public Dictionary<Windows.ControlColorGroup, System.Numerics.Vector3> ControlColors { get; set; } = new();

    /// <summary>이 창에만 적용하는 컨트롤 불투명도(0~1, 묶음마다). 없는 묶음은 스타일 값을 따른다</summary>
    public Dictionary<Windows.ControlColorGroup, float> ControlOpacity { get; set; } = new();

    /// <summary>
    /// 마지막으로 맞춘 일괄 불투명도(0~1). 움직이면 배경과, 글자를 뺀 모든 묶음의 불투명도를 이 값으로 맞춘다.
    /// null 이면 한 번도 맞추지 않음
    /// </summary>
    public float? MasterOpacity { get; set; }

    /// <summary>이 창의 폰트와 크기 (Dalamud 폰트 선택 창에서 고른 값). null 이면 Dalamud 기본 폰트</summary>
    public Dalamud.Interface.FontIdentifier.SingleFontSpec? WindowFont { get; set; }

    /// <summary>이 창에만 적용할 Dalamud 스타일 이름 (스타일 편집기에서 저장한 것 또는 내장). null 이면 Dalamud 설정을 따른다</summary>
    public string? WindowStyleName { get; set; }

    /// <summary>
    /// 번역 도구. null 이면 아직 고르지 않았다 — 처음 설치한 사람에게 '번역 도구' 탭을 열어 고르게 한다.
    /// 사람마다 쓸 수 있는 도구(구독·GPU)가 달라 하나를 기본으로 정해 두지 않는다
    /// </summary>
    public TranslationEngine? Engine { get; set; }

    /// <summary>
    /// 1순위(<see cref="Engine"/>)에 문제가 생기면 이어서 쓸 도구들 (2순위부터 순서대로). 비면 1순위만 쓴다.
    /// 읽을 때는 <see cref="EngineChain"/> 로 1순위·겹친 것을 걸러 쓴다
    /// </summary>
    public List<TranslationEngine> FallbackEngines { get; set; } = [];

    public ClaudeSettings Claude { get; set; } = new();
    public CodexSettings Codex { get; set; } = new();
    public OllamaSettings Ollama { get; set; } = new();

    /// <summary>플러그인에 들어 있는 기본 용어를 쓸지. 끄면 내 용어만 쓴다</summary>
    public bool UseDefaultGlossary { get; set; } = true;

    /// <summary>내 용어 (한 줄에 '일본어 → 한국어'). 기본 용어와 일본어가 같으면 이쪽이 우선한다</summary>
    public string PersonalGlossary { get; set; } = "";

    /// <summary>
    /// 버전 0 의 용어집: null 이면 기본 용어집, 빈 문자열이면 용어집 없음, 그 밖은 기본 용어집을 고친 전체 텍스트.
    /// 이렇게 두면 한 번 고친 사람은 기본 용어집이 늘어도 받지 못해 버전 1 에서 나눴다. 옮길 때만 읽고 null 로 비운다
    /// </summary>
    public string? Glossary { get; set; }

    /// <summary>
    /// 번역하지 않을 채널 묶음. 끈 것만 적어, 나중에 묶음이 늘어도 새 묶음은 기본으로 켜진다
    /// </summary>
    public HashSet<TranslateChannelGroup> DisabledTranslateChannels { get; set; } = [];

    /// <summary>
    /// 개발용: 번역 품질 개선용 표본 기록을 남길 폴더 (<see cref="SampleLog"/>). 설정 화면에는 없고 설정 파일에 직접 적는다.
    /// 비어 있으면 아무것도 기록하지 않는다
    /// </summary>
    public string? SampleLogDirectory { get; set; }

    /// <summary>
    /// 받은 채팅 창이 열려 있었는지. 게임·플러그인을 다시 켜면 이대로 연다 — 매번 /achat 을 치지 않게.
    /// 처음 설치했을 때도 창이 보이게 기본은 연다
    /// </summary>
    public bool MainWindowOpen { get; set; } = true;

    /// <summary>보내기 위치. 기본은 받은 채팅 아래</summary>
    public SendPanelPlacement SendPanelPlacement { get; set; } = SendPanelPlacement.BelowChat;

    /// <summary>
    /// 게임 화면에서 보내기의 한국어 입력칸으로 가는 단축키의 키. NO_KEY 면 단축키를 쓰지 않는다.
    /// 기본은 Shift+Enter — 게임의 Enter(채팅 입력)와 짝이 되게
    /// </summary>
    public VirtualKey FocusInputKey { get; set; } = VirtualKey.RETURN;

    /// <summary>단축키와 같이 누를 키: NO_KEY(없음)·CONTROL·SHIFT·MENU(Alt)</summary>
    public VirtualKey FocusInputModifier { get; set; } = VirtualKey.SHIFT;

    /// <summary>
    /// 한국어 입력칸에서 흐린 글자로 보이는 보낸 글 자동완성을 채우는 키. NO_KEY 면 자동완성을 쓰지 않는다.
    /// 기본은 Shift+Tab — Tab 은 게임처럼 자동 번역 정형문에 쓴다
    /// </summary>
    public VirtualKey HistoryCompleteKey { get; set; } = VirtualKey.TAB;

    /// <summary>자동완성 키와 같이 누를 키: NO_KEY(없음)·CONTROL·SHIFT·MENU(Alt)</summary>
    public VirtualKey HistoryCompleteModifier { get; set; } = VirtualKey.SHIFT;

    /// <summary>
    /// 알트탭 등으로 게임에 돌아오면 한/영 상태를 떠나기 전대로 되돌릴지 (<see cref="ImeModeKeeper"/>).
    /// Windows 11 의 새 한국어 IME 가 돌아올 때마다 영어로 바꾸는 것을 막는다
    /// </summary>
    public bool KeepImeModeOnRefocus { get; set; } = true;

    /// <summary>
    /// 게임 채팅창(ChatLog)이 화면에 보일 때만 이 플러그인 창을 보일지. 로딩 화면·타이틀·캐릭터 선택처럼 채팅을 쓸 수 없는
    /// 동안은 숨긴다. 컷신·GPose·UI 숨기기 때는 이 설정과 상관없이 Dalamud 가 숨긴다
    /// </summary>
    public bool ShowOnlyWithGameChat { get; set; } = true;

    /// <summary>
    /// 받은 채팅 창의 탭들 (왼쪽부터). 늘 하나 이상 있다 — <see cref="EnsureChatTabs"/>.
    /// 기본값을 여기서 채우면 설정을 읽을 때 저장된 탭 뒤에 덧붙어 늘어나므로 비워 두고 읽은 뒤에 채운다
    /// </summary>
    public List<ChatTab> ChatTabs { get; set; } = [];

    /// <summary>보고 있지 않은 채팅 탭에 새 대화가 오면 붙는 점의 색(RGB 0~1). null 이면 기본 주황색</summary>
    public System.Numerics.Vector3? UnreadDotColor { get; set; }

    /// <summary>
    /// 번역한 줄에 원문도 같이 보일지. 끄면 원문 자리에 번역문만 보이고, 원문은 줄에 마우스를 올리면 보이고 누르면 복사된다.
    /// 표본 기록은 이 설정과 상관없이 원문을 남긴다
    /// </summary>
    public bool ShowOriginalText { get; set; }

    /// <summary>받은 채팅에 보낸 사람 이름을 어떻게 보일지. 귓속말 대상 등에는 늘 전체 이름을 쓴다</summary>
    public SenderNameStyle SenderNameStyle { get; set; } = SenderNameStyle.Full;

    /// <summary>
    /// 보낸 한국어 글 (오래된 것부터, 최대 <see cref="AetheryteChat.SentHistory.MaxCount"/>개). 보내기 입력칸의 위·아래 화살표와
    /// 자동완성이 쓴다 (<see cref="AetheryteChat.SentHistory"/>)
    /// </summary>
    public List<string> SentHistory { get; set; } = [];

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);

    public const int CurrentVersion = 2;

    /// <summary>
    /// 번역에 쓸 도구들을 우선순위대로: 1순위 다음에 예비 도구. 1순위를 고르지 않았으면 비어 있다.
    /// 설정 파일을 손으로 고쳐 같은 도구가 여러 번 있거나 모르는 값이 있어도 한 번씩만 남긴다
    /// </summary>
    internal List<TranslationEngine> EngineChain() =>
        Engine is not { } primary
            ? []
            : [primary, .. FallbackEngines.Where(e => e != primary && Enum.IsDefined(e)).Distinct()];

    /// <summary>번역에 쓸 용어집: 기본 용어(켜 두었으면) + 내 용어</summary>
    internal TermGlossary BuildGlossary() =>
        TermGlossary.Merge(UseDefaultGlossary ? TermGlossary.Default : TermGlossary.Empty, TermGlossary.Parse(PersonalGlossary));

    /// <summary>
    /// 채팅 탭이 하나도 없으면(처음 설치·이 기능 전의 설정) 모든 채널을 보이는 탭 하나를 만든다.
    /// 설정 파일을 손으로 고쳐 비거나 ID 가 겹친 탭도 바로잡는다. 바꿨으면 true (저장은 부르는 쪽이 한다)
    /// </summary>
    internal bool EnsureChatTabs()
    {
        var changed = ChatTabs.RemoveAll(t => t is null) > 0;
        var ids = new HashSet<Guid>();
        foreach (var tab in ChatTabs)
        {
            tab.HiddenChannels ??= [];
            tab.Name ??= "";
            if (!ids.Add(tab.Id))
            {
                tab.Id = Guid.NewGuid();
                ids.Add(tab.Id);
                changed = true;
            }
        }
        if (ChatTabs.Count == 0)
        {
            ChatTabs.Add(new ChatTab());
            changed = true;
        }
        return changed;
    }

    /// <summary>이전 버전의 설정을 지금 형식으로 옮긴다. 바꿨으면 true (저장은 부르는 쪽이 한다)</summary>
    internal bool Migrate()
    {
        if (Version >= CurrentVersion)
            return false;

        if (Version < 1)
        {
            if (Glossary == "")
            {
                UseDefaultGlossary = false; // '용어집 없음' 이던 사람은 그대로 용어 없이 번역한다
            }
            else if (Glossary is not null)
            {
                // 기본 용어와 똑같은 줄은 빼고 나머지(고치거나 덧붙인 줄)를 내 용어로 옮긴다
                var defaults = TermGlossary.Default.Entries.ToHashSet();
                PersonalGlossary = string.Join('\n', Glossary.ReplaceLineEndings("\n").Split('\n')
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0 && !(TermGlossary.ParseLine(l) is { } e && defaults.Contains(e))));
            }
            Glossary = null;
        }

        // 입력칸 단축키 기본값을 Ctrl+Enter 에서 Shift+Enter 로 바꿨다. 예전 기본값을 그대로 쓰던 사람만 옮기고, 직접 고른 키는 둔다
        if (Version < 2 && FocusInputKey == VirtualKey.RETURN && FocusInputModifier == VirtualKey.CONTROL)
            FocusInputModifier = VirtualKey.SHIFT;

        Version = CurrentVersion;
        return true;
    }
}
