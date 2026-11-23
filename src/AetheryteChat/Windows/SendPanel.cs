using AetheryteChat.Translation;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using static AetheryteChat.Windows.UiCommon;

namespace AetheryteChat.Windows;

/// <summary>
/// 보내기 화면: 한국어 입력 → Enter(번역) → 일본어와 '다시 한국어로' 확인 → Enter 한 번 더(보내기).
/// 사용자가 일본어를 읽지 못하므로 일본어는 고칠 수 없게 보여 주고, 뜻은 다시 옮긴 한국어로 확인한다.
/// 채팅 아래와 따로 뗀 창 두 곳에서 같은 인스턴스를 그려, 보내기 위치를 바꿔도 입력하던 글이 남는다.
/// </summary>
internal sealed class SendPanel(Plugin plugin)
{
    // 상태. 그리는 쪽(게임 스레드)만 읽고 쓴다 — 번역·전송이 끝나면 결과를 게임 스레드로 넘겨 한꺼번에 반영한다.
    // 백그라운드에서 여러 필드를 하나씩 바꾸면 그 사이에 입력을 비우거나 새 번역을 시작했을 때 이전 결과와 섞인다
    private string _koreanInput = "";
    private string _translatedFrom = ""; // 지금 일본어를 만든 한국어 — 입력이 이와 다르면 다시 번역해야 한다
    private string _japanese = "";
    private string _engine = "";         // 지금 일본어를 만든 도구 (표본 기록용)
    private string _back = "";           // 일본어를 다시 한국어로 옮긴 것 (뜻 확인용)
    private TranslationState _backState = TranslationState.None;
    private int _requestId;              // 새 번역을 시작하면 늘린다 — 늦게 끝난 이전 결과를 버리는 데 쓴다
    private string _channelKey = SendChannel.AutoKey; // 기본: 게임 입력창의 현재 채널
    private string _tellTarget = "";
    private bool _busy;                  // 번역 또는 전송 중. 뜻 확인은 보내기를 막지 않는다
    private string _sendStatus = "";
    private bool _sendStatusIsError;
    private bool _focusInput;            // 다음에 그릴 때 한국어 입력칸에 포커스를 준다
    private bool _inputActive;           // 지난 프레임에 한국어 입력칸에 글을 쓰고 있었는지
    private long _inputActiveAt;         // 마지막으로 입력칸에 있던 시각 (Environment.TickCount64)
    private readonly SentHistory _history = new(plugin.Configuration);
    private int _historyIndex = -1;      // 위·아래 화살표로 불러온 보낸 글의 위치. -1 이면 불러오지 않았다(직접 입력 중)
    private bool _cursorAtEnd;           // 입력칸의 커서가 글 끝에 있는지 — 끝에 있을 때만 자동완성 안내를 보인다
    private string _typed = "";          // 입력칸에 보이는 글 (조합 중인 한글 포함) — 자동완성 안내를 이것으로 찾는다
    private bool _completeHistory;       // 이번 프레임에 자동완성 키를 눌렀다 — 입력칸 콜백에서 채운다
    private ImGui.ImGuiInputTextCallbackPtrDelegate? _inputCallback;

    // 보낼 일본어 속 정형문 표시와 짝지을 정형문 (표시의 차례대로)
    private IReadOnlyList<AutoTranslateEntry> _japaneseEntries = [];
    private string? _missingAutoTranslate; // 번역문에서 정형문을 찾지 못했으면 그 안내 — 보내지 못하게 한다

    // 정형문 후보 목록. 비어 있으면 닫혀 있다. 위치는 입력칸 글의 UTF-8 바이트 위치 (ImGui 콜백과 같은 단위)
    private List<AutoTranslateEntry> _candidates = [];
    private int _candidateIndex;
    private int _candidateStart;         // 후보로 바꿀 범위 (찾은 말)
    private int _candidateEnd;
    private bool _candidateScroll;       // 고른 후보가 보이게 목록을 굴린다
    private bool _candidatesHovered;     // 지난 프레임에 마우스가 목록 위에 있었는지 — 누르는 동안 입력칸이 풀려도 닫지 않는다
    private int _pendingCursor = -1;     // 입력칸이 풀린 채 정형문을 넣었으면 다시 들어갈 때 커서를 둘 위치

    private const int MaxCandidates = 200;
    private const int VisibleCandidates = 8;

    private bool CandidatesOpen => _candidates.Count > 0;

    // Enter 는 번역·보내기, 위·아래 화살표는 보낸 글 불러오기, Tab 은 정형문·자동완성. Always·Edit 는 커서 위치·직접 고친 것을 보려고
    private const ImGuiInputTextFlags InputFlags = ImGuiInputTextFlags.EnterReturnsTrue
        | ImGuiInputTextFlags.CallbackHistory | ImGuiInputTextFlags.CallbackCompletion
        | ImGuiInputTextFlags.CallbackEdit | ImGuiInputTextFlags.CallbackAlways;

    /// <summary>단축키로 입력칸에 가려고 기다리는 중인지. 채팅 아래에 붙였으면 받은 채팅 창이 채팅 탭을 연다</summary>
    public bool FocusPending => _focusInput;

    /// <summary>다음에 그릴 때 이 화면이 든 창을 앞으로 가져오고 한국어 입력칸에 포커스를 준다</summary>
    public void RequestFocus() => _focusInput = true;

    /// <summary>남아 있는 보낸 글 기록 수 (설정 화면에 보인다)</summary>
    public int HistoryCount => _history.Items.Count;

    /// <summary>보낸 글 기록을 모두 지운다. 화살표로 불러오던 중이었어도 처음부터 다시 시작한다</summary>
    public void ClearHistory()
    {
        _history.Clear();
        _historyIndex = -1;
    }

    /// <summary>
    /// 게임 쪽에서 본 단축키를 무시할지 — 입력칸에 있는 동안은 이 화면이 단축키를 받아 포커스를 푼다.
    /// 시각도 보는 것은 채팅 탭을 떠나 이 화면을 그리지 않게 되어도 '입력 중' 이 남지 않게 하려는 것
    /// </summary>
    public bool IgnoresGameHotkey => _inputActive && Environment.TickCount64 - _inputActiveAt < 200;

    /// <param name="compact">
    /// 채팅 아래에 붙일 때. 채널 이름을 목록 상자 앞에 두고, '한국어' 이름표 대신 입력칸 안내를 쓰고,
    /// 번역 전의 빈 안내와 엔진 상태(채팅 윗줄에 있음)를 빼서 세로 공간을 아낀다
    /// </param>
    public void Draw(bool compact)
    {
        var queue = plugin.TranslationQueue;

        var channel = DrawChannelSelector(compact);
        var prefix = channel.NeedsTellTarget ? $"/t {_tellTarget.Trim()}" : channel.Prefix;

        if (_focusInput)
        {
            _focusInput = false;
            ImGui.SetWindowFocus();
            ImGui.SetKeyboardFocusHere(); // 바로 아래 입력칸
        }

        _inputCallback ??= OnInputCallback;
        // 입력칸에 있는 동안 자동완성 키를 눌렀으면 이번 프레임의 콜백에서 채운다 (Tab 이면 정형문 Tab 콜백이 맡는다)
        var config = plugin.Configuration;
        _completeHistory = _inputActive && !HistoryCompleteIsTab
                           && KeyPressed(config.HistoryCompleteKey, config.HistoryCompleteModifier);
        bool enter;
        if (compact)
        {
            ImGui.SetNextItemWidth(-1);
            enter = ImGui.InputTextWithHint("##ko", "한국어로 입력하고 Enter", ref _koreanInput, 500, InputFlags, _inputCallback);
        }
        else
        {
            ImGuiHelpers.ScaledDummy(8); // 설정 탭처럼 묶음 사이를 띄운다
            ImGui.TextUnformatted("한국어");
            ImGui.SetNextItemWidth(-1);
            enter = ImGui.InputText("##ko", ref _koreanInput, 500, InputFlags, _inputCallback);
        }
        var inputActive = ImGui.IsItemActive();
        DrawMarkerColors(inputActive ? _typed : _koreanInput);
        if (inputActive && _cursorAtEnd && _historyIndex < 0 && !CandidatesOpen
            && config.HistoryCompleteKey != VirtualKey.NO_KEY && _history.Suggest(_typed) is { } suggestion)
            DrawSuggestion(_typed, suggestion);

        // 입력칸에 있는 동안 단축키를 한 번 더 누르면 빠져나온다. 단축키가 Shift+Enter 처럼 Enter 를 쓰면 입력칸이 Enter 로도 받으므로
        // 번역·보내기로 넘어가지 않게 한다
        var releaseByHotkey = _inputActive && HotkeyPressed();
        _inputActive = inputActive;
        if (_inputActive)
            _inputActiveAt = Environment.TickCount64;
        if (releaseByHotkey)
        {
            enter = false;
            _inputActive = false;
            CloseCandidates();
            ReleaseFocus();
            plugin.WaitHotkeyKeyUp(); // 누르고 있는 동안 게임 쪽에서 다시 들어가지 않게
        }
        else if (_inputActive && ChannelHotkeys.Pressed() is { } channelHotkey)
        {
            // 입력칸에 있는 동안은 게임이 키를 받지 못하므로 게임의 채널 단축키를 여기서 대신 처리한다
            ApplyChannelHotkey(channelHotkey);
        }

        // 정형문 후보가 떠 있으면 Enter 는 번역 대신 고른 정형문을 넣는다 (Enter 를 누르면 입력칸이 풀려 다시 들어간다).
        // 입력칸을 떠나면(Esc·다른 곳을 누름) 닫는다 — 목록을 누르는 중에는 입력칸이 풀려도 닫지 않는다
        if (enter && CandidatesOpen)
        {
            enter = false;
            InsertCandidateIntoText(_candidateIndex);
        }
        else if (CandidatesOpen && !_inputActive && !_candidatesHovered && !_focusInput)
        {
            CloseCandidates();
        }
        if (CandidatesOpen)
            DrawCandidates();

        var korean = _koreanInput.Trim();

        // 입력칸을 비우면 남아 있던 번역·뜻 확인·안내를 지워 처음 크기로 돌아간다 (진행 중인 번역 결과도 버린다)
        if (korean.Length == 0 && HasLeftovers)
            Reset();

        // 정형문과 기호뿐인 글은 번역할 것이 없다 — 입력이 바뀔 때마다 보낼 일본어를 바로 채워 Enter 한 번에 보낸다.
        // 번역 도구를 거치지 않으므로 도구가 준비되지 않아도 된다
        if (!_busy && korean.Length > 0 && korean != _translatedFrom && IsAutoTranslateOnly(korean))
            Translate(korean);

        var hasTranslation = _japanese.Length > 0;
        var stale = hasTranslation && korean != _translatedFrom;
        var sendError = !hasTranslation || stale ? null : SendError(channel, prefix);

        // 번역문에서 정형문을 찾지 못했으면 한국어를 그대로 두고 다시 번역할 수 있게 한다
        var canTranslate = !_busy && queue.Status == EngineStatus.Ready && korean.Length > 0
                           && (!hasTranslation || stale || _missingAutoTranslate is not null);
        var canSend = !_busy && hasTranslation && !stale && sendError is null;

        using (ImRaii.Disabled(!canTranslate))
        {
            if (ImGui.Button("번역") && canTranslate)
                Translate(korean);
        }
        Layout.SameLineIfFits(Layout.ButtonWidth("보내기"));
        using (ImRaii.Disabled(!canSend))
        {
            if (ImGui.Button("보내기") && canSend)
                SendAndReleaseFocus(channel.Key, prefix);
        }
        var enterHint = canSend ? "Enter: 보내기" : "Enter: 번역";
        Layout.SameLineIfFits(Layout.TextWidth(enterHint));
        ImGui.TextColored(DimColor, enterHint);

        if (enter)
        {
            if (canSend)
            {
                SendAndReleaseFocus(channel.Key, prefix);
            }
            else
            {
                // Enter 로 번역하면 입력칸에 머물러 한 번 더 누르면 보내지게 한다 (Enter 를 누르면 입력칸이 풀린다)
                _focusInput = true;
                if (canTranslate)
                    Translate(korean);
            }
        }

        if (!compact)
            ImGuiHelpers.ScaledDummy(4);
        DrawTranslationCheck(stale, compact);

        if (sendError is not null)
            WrappedText.Draw(sendError, ErrorColor);
        if (_sendStatus.Length > 0)
            WrappedText.Draw(_sendStatus, _sendStatusIsError ? ErrorColor : DimColor);
    }

    /// <summary>
    /// 한국어 입력칸의 콜백. 위·아래 화살표로 보낸 글을 불러오고, Tab 으로 정형문 후보를 띄우고,
    /// 자동완성 키(기본 Shift+Tab)로 자동완성 안내의 글을 채운다.
    /// 정형문 후보가 떠 있는 동안은 위·아래 화살표로 후보를 고르고 Tab 으로 넣는다.
    /// ImGui 는 한 프레임에 한 가지 일(화살표·Tab·고침·그 밖)로만 부르므로 커서 위치는 어느 경우든 끝에서 다시 본다
    /// </summary>
    private int OnInputCallback(ImGuiInputTextCallbackDataPtr data)
    {
        // 입력칸이 풀린 채(Enter·마우스) 정형문을 넣었으면 다시 들어왔을 때 커서를 넣은 정형문 뒤에 둔다
        if (_pendingCursor >= 0)
        {
            data.CursorPos = Math.Min(_pendingCursor, data.BufTextLen);
            data.SelectionStart = data.SelectionEnd = data.CursorPos;
            _pendingCursor = -1;
        }

        // 자동완성 키(기본 Shift+Tab)는 입력칸 콜백으로 오지 않아 그리기 전에 본 것을 여기서 채운다
        if (_completeHistory)
        {
            _completeHistory = false;
            CompleteHistory(data);
        }

        switch (data.EventFlag)
        {
            case ImGuiInputTextFlags.CallbackHistory:
                if (CandidatesOpen)
                    MoveCandidate(data.EventKey == ImGuiKey.UpArrow ? -1 : 1);
                else
                    RecallHistory(data, data.EventKey == ImGuiKey.UpArrow ? -1 : 1);
                break;
            case ImGuiInputTextFlags.CallbackCompletion:
                // Tab 은 정형문. 자동완성 키도 Tab 으로 정했으면 정형문 후보가 없을 때만 자동완성
                if (CandidatesOpen)
                    InsertCandidate(data);
                else if (!OpenCandidates(data) && HistoryCompleteIsTab)
                    CompleteHistory(data);
                break;
            case ImGuiInputTextFlags.CallbackEdit:
                _historyIndex = -1; // 불러온 글을 고치면 다시 입력하는 글로 본다 — 다음 위 화살표는 가장 최근 글부터
                if (CandidatesOpen)
                    OpenCandidates(data); // 고친 말로 다시 찾는다. 후보가 없어지면 닫힌다
                break;
            case ImGuiInputTextFlags.CallbackAlways:
                // 좌우 화살표·마우스로 커서를 옮기면 찾은 말에서 벗어나므로 닫는다
                if (CandidatesOpen && data.CursorPos != _candidateEnd)
                    CloseCandidates();
                break;
        }
        UpdateTyped(data);
        return 0;
    }

    /// <summary>
    /// 자동완성 안내에 쓸 '입력한 글' 과 '커서가 글 끝인지' 를 정한다. 한글을 조합하는 동안 Dalamud 는 조합 중인 글자를
    /// 입력칸 글에 넣고 선택해 두므로, 선택만 보고 판단하면 조합 중에는 안내가 사라진다. IME 에서 조합 중인 글자를 읽어
    /// 그 글자가 글 끝에서 선택돼 있으면 끝에 있는 것으로 본다. 조합 중인 글자가 입력칸 글에 없으면 뒤에 붙여 찾는다
    /// </summary>
    private void UpdateTyped(ImGuiInputTextCallbackDataPtr data)
    {
        var text = BufferText(data);
        var composition = ImeModeKeeper.CompositionString();
        var end = data.BufTextLen;
        var plainEnd = data.CursorPos == end && !data.HasSelection();
        var compositionEnd = composition.Length > 0
                             && Math.Max(data.CursorPos, Math.Max(data.SelectionStart, data.SelectionEnd)) == end;
        _cursorAtEnd = plainEnd || compositionEnd;
        _typed = composition.Length > 0 && !text.EndsWith(composition, StringComparison.Ordinal) ? text + composition : text;
    }

    /// <summary>
    /// 커서 앞의 말로 정형문 후보를 찾아 목록을 연다. 찾지 못하면 목록을 닫고 false.
    /// </summary>
    private bool OpenCandidates(ImGuiInputTextCallbackDataPtr data)
    {
        var before = System.Text.Encoding.UTF8.GetString(data.BufTextSpan[..data.CursorPos]);
        if (plugin.AutoTranslate is not { } dictionary || FindCandidates(dictionary, before) is not { } found)
        {
            CloseCandidates();
            return false;
        }
        _candidates = found.Entries;
        _candidateIndex = 0;
        _candidateStart = System.Text.Encoding.UTF8.GetByteCount(before.AsSpan(0, found.Start));
        _candidateEnd = data.CursorPos;
        _candidateScroll = true;
        return true;
    }

    /// <summary>
    /// 커서 앞의 글에서 찾을 말과 그 후보를 고른다. 바로 앞 정형문 뒤부터, 공백 뒤마다 말이 시작할 수 있다.
    /// 긴 말부터 그 말로 시작하는 정형문을 찾아('일본어로 대' → '일본어로 대화해도 될까요?') 처음 나온 것을 쓰고,
    /// 하나도 없으면 마지막 낱말이 들어 있는 정형문을 찾는다. 커서가 정형문 표시 안에 있으면 찾지 않는다
    /// </summary>
    private static (int Start, List<AutoTranslateEntry> Entries)? FindCandidates(AutoTranslateDictionary dictionary, string before)
    {
        var first = before.LastIndexOf(AutoTranslateMarkers.Close) + 1;
        if (before.IndexOf(AutoTranslateMarkers.Open, first) >= 0)
            return null;

        var starts = new List<int>();
        for (var i = first; i < before.Length; i++)
        {
            if (!char.IsWhiteSpace(before[i]) && (i == first || char.IsWhiteSpace(before[i - 1])))
                starts.Add(i);
        }
        if (starts.Count == 0)
            return null;

        foreach (var start in starts)
        {
            var prefixed = dictionary.Search(before[start..], MaxCandidates, prefixOnly: true);
            if (prefixed.Count > 0)
                return (start, prefixed);
        }
        var last = starts[^1];
        var containing = dictionary.Search(before[last..], MaxCandidates);
        return containing.Count > 0 ? (last, containing) : null;
    }

    private void MoveCandidate(int step)
    {
        _candidateIndex = (_candidateIndex + step + _candidates.Count) % _candidates.Count;
        _candidateScroll = true;
    }

    /// <summary>입력칸에 있는 동안(Tab) 고른 정형문을 찾은 말 자리에 넣는다</summary>
    private void InsertCandidate(ImGuiInputTextCallbackDataPtr data)
    {
        var entry = _candidates[_candidateIndex];
        var token = AutoTranslateMarkers.Wrap(entry.Text);
        var end = Math.Min(_candidateEnd, data.BufTextLen);
        var start = Math.Min(_candidateStart, end);
        data.DeleteChars(start, end - start);
        data.InsertChars(start, token);
        data.CursorPos = Math.Min(start + System.Text.Encoding.UTF8.GetByteCount(token), data.BufTextLen);
        data.SelectionStart = data.SelectionEnd = data.CursorPos;
        plugin.AutoTranslate?.Remember(entry);
        CloseCandidates();
    }

    /// <summary>
    /// 입력칸이 풀린 때(Enter·목록을 마우스로 누름) 고른 정형문을 입력한 글에 바로 넣고, 입력칸으로 돌아가게 한다.
    /// 커서는 다시 들어갔을 때 콜백이 넣은 정형문 뒤에 둔다
    /// </summary>
    private void InsertCandidateIntoText(int index)
    {
        var entry = _candidates[index];
        var token = AutoTranslateMarkers.Wrap(entry.Text);
        var bytes = System.Text.Encoding.UTF8.GetBytes(_koreanInput);
        var end = Math.Min(_candidateEnd, bytes.Length);
        var start = Math.Min(_candidateStart, end);
        _koreanInput = System.Text.Encoding.UTF8.GetString(bytes, 0, start) + token
                       + System.Text.Encoding.UTF8.GetString(bytes, end, bytes.Length - end);
        _pendingCursor = start + System.Text.Encoding.UTF8.GetByteCount(token);
        plugin.AutoTranslate?.Remember(entry);
        CloseCandidates();
        _focusInput = true;
    }

    private void CloseCandidates()
    {
        _candidates = [];
        _candidatesHovered = false;
    }

    /// <summary>
    /// 입력칸 아래에 정형문 후보 목록을 그린다. 목록이 길면 몇 줄만 보이고 굴린다. 오른쪽에 흐리게 묶음 이름을 붙인다
    /// </summary>
    private void DrawCandidates()
    {
        var style = ImGui.GetStyle();
        var rows = Math.Min(_candidates.Count, VisibleCandidates);
        var height = rows * ImGui.GetTextLineHeightWithSpacing() - style.ItemSpacing.Y + style.WindowPadding.Y * 2;
        int? clicked = null;
        using (var child = ImRaii.Child("##autotranslate", new System.Numerics.Vector2(-1, height), true))
        {
            if (child.Success)
            {
                for (var i = 0; i < _candidates.Count; i++)
                {
                    var entry = _candidates[i];
                    var selected = i == _candidateIndex;
                    if (ImGui.Selectable($"{entry.Text}##candidate{i}", selected))
                        clicked = i;
                    if (selected && _candidateScroll)
                        ImGui.SetScrollHereY();
                    if (entry.Category.Length > 0)
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(DimColor, entry.Category);
                    }
                }
                _candidateScroll = false;
            }
        }
        _candidatesHovered = ImGui.IsMouseHoveringRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        ImGui.TextColored(DimColor, "정형문 — ↑↓: 고르기, Tab·Enter: 넣기");

        if (clicked is { } index)
            InsertCandidateIntoText(index);
    }

    /// <summary>
    /// 보낸 글을 불러온다. step 이 -1 이면 이전(위 화살표), 1 이면 다음(아래 화살표).
    /// 가장 오래된 글에서 위로 가면 그대로 두고, 가장 최근 글에서 아래로 가면 입력칸을 비운다
    /// </summary>
    private void RecallHistory(ImGuiInputTextCallbackDataPtr data, int step)
    {
        var items = _history.Items;
        if (items.Count == 0)
            return;
        if (_historyIndex >= items.Count)
            _historyIndex = -1; // 그사이 기록이 줄었으면 처음부터

        int index;
        if (step < 0)
            index = _historyIndex < 0 ? items.Count - 1 : Math.Max(0, _historyIndex - 1);
        else if (_historyIndex < 0)
            return; // 불러오지 않은 채 아래로 가면 입력하던 글을 지우지 않는다
        else
            index = _historyIndex + 1 < items.Count ? _historyIndex + 1 : -1;

        _historyIndex = index;
        ReplaceBuffer(data, index < 0 ? "" : items[index]);
    }

    private static string BufferText(ImGuiInputTextCallbackDataPtr data) =>
        System.Text.Encoding.UTF8.GetString(data.BufTextSpan[..data.BufTextLen]);

    /// <summary>입력칸의 글을 text 로 바꾸고 커서를 끝에 둔다</summary>
    private static void ReplaceBuffer(ImGuiInputTextCallbackDataPtr data, string text)
    {
        data.DeleteChars(0, data.BufTextLen);
        data.InsertChars(0, text);
        data.CursorPos = data.BufTextLen;
        data.SelectionStart = data.SelectionEnd = data.CursorPos;
    }

    /// <summary>
    /// 입력한 글 바로 뒤에 자동완성으로 채워질 나머지를 흐린 글자로 겹쳐 그린다. 바로 앞 컨트롤이 입력칸이어야 한다.
    /// 입력한 글이 칸보다 길어 옆으로 밀렸으면 그릴 자리를 알 수 없어 그리지 않는다
    /// </summary>
    private static void DrawSuggestion(string typed, string suggestion)
    {
        var padding = ImGui.GetStyle().FramePadding;
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var right = max.X - padding.X;
        var pos = new System.Numerics.Vector2(min.X + padding.X + ImGui.CalcTextSize(typed).X, min.Y + padding.Y);
        if (pos.X >= right)
            return;

        var drawList = ImGui.GetWindowDrawList();
        drawList.PushClipRect(min, new System.Numerics.Vector2(right, max.Y), true);
        drawList.AddText(pos, ImGui.GetColorU32(DimColor), suggestion[typed.Length..]);
        drawList.PopClipRect();
    }

    /// <summary>
    /// 입력칸의 정형문 화살표 위에 같은 글자를 게임처럼 색을 입혀 겹쳐 그린다. ImGui 입력칸은 글자마다 색을 줄 수 없다.
    /// 바로 앞 컨트롤이 입력칸이어야 한다. 글이 칸보다 길어 옆으로 밀렸으면 자리를 알 수 없어 그리지 않는다
    /// </summary>
    private static void DrawMarkerColors(string text)
    {
        if (!AutoTranslateMarkers.Contains(text))
            return;
        var padding = ImGui.GetStyle().FramePadding;
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var left = min.X + padding.X;
        if (left + ImGui.CalcTextSize(text).X > max.X - padding.X)
            return;

        var drawList = ImGui.GetWindowDrawList();
        for (var i = 0; i < text.Length; i++)
        {
            if (AutoTranslateMarkerColor(text[i]) is not { } color)
                continue;
            var x = left + ImGui.CalcTextSize(text.AsSpan(0, i)).X;
            drawList.AddText(new System.Numerics.Vector2(x, min.Y + padding.Y), ImGui.GetColorU32(color), text[i].ToString());
        }
    }

    private void DrawTranslationCheck(bool stale, bool compact)
    {
        if (_japanese.Length == 0)
        {
            if (!compact)
                WrappedText.Draw("번역하면 여기에 일본어와, 그 일본어를 다시 한국어로 옮긴 뜻이 나옵니다.", DimColor);
            return;
        }

        DrawLabeled("보낼 일본어", _japanese, null);

        var (back, backColor) = _backState switch
        {
            TranslationState.Pending => ("… 확인 중 (기다리지 않고 보내셔도 됩니다)", DimColor),
            TranslationState.Done => (_back, TranslationColor),
            TranslationState.Failed => ($"확인 실패: {_back}", ErrorColor),
            _ => ("", DimColor),
        };
        if (back.Length > 0)
            DrawLabeled("다시 한국어로 (뜻 확인)", back, backColor);

        if (stale)
            WrappedText.Draw("한국어가 바뀌었습니다 — Enter로 다시 번역해 주세요.", ErrorColor);
    }

    /// <summary>
    /// 이름표와 내용. 내용이 이름표 옆에 한 줄로 들어가면 같은 줄에, 아니면 다음 줄에 들여 쓰고 줄바꿈한다.
    /// color 가 null 이면 기본 글자색
    /// </summary>
    private static void DrawLabeled(string label, string text, System.Numerics.Vector4? color)
    {
        ImGui.TextColored(DimColor, label);
        // 한 줄에 들어가도 WrappedText 로 그린다 — 정형문 화살표에 색을 입히려고
        if (Layout.SameLineIfFits(Layout.TextWidth(text)))
        {
            if (color is { } c)
                WrappedText.Draw(text, c);
            else
                WrappedText.Draw(text);
            return;
        }

        using (ImRaii.PushIndent())
        {
            if (color is { } c)
                WrappedText.Draw(text, c);
            else
                WrappedText.Draw(text);
        }
    }

    private string? SendError(SendChannel channel, string prefix)
    {
        if (channel.NeedsTellTarget && string.IsNullOrWhiteSpace(_tellTarget))
            return "귓속말 받는 사람을 적어 주세요 (이름 성 또는 이름 성@서버).";
        if (_missingAutoTranslate is not null)
            return _missingAutoTranslate;
        return ChatSender.Validate(prefix, _japanese, _japaneseEntries);
    }

    /// <summary>정형문과 기호·공백뿐이라 번역 없이 보낼 수 있는 글인지</summary>
    private bool IsAutoTranslateOnly(string korean) =>
        AutoTranslateMarkers.Contains(korean)
        && AutoTranslateDictionary.Prepare(korean, plugin.AutoTranslate, out _)?.Direct is not null;

    /// <summary>
    /// 한국어를 일본어로 번역한다. 정형문은 번역기에 그 일본어 문구로 넘기고, 결과에서 다시 찾아 정형문으로 되돌린다.
    /// 정형문과 기호뿐이면 번역하지 않는다
    /// </summary>
    private void Translate(string korean)
    {
        var draft = AutoTranslateDictionary.Prepare(korean, plugin.AutoTranslate, out var error);
        if (draft is null)
        {
            SetStatus(error ?? "", true);
            return;
        }

        var id = ++_requestId;
        _engine = plugin.TranslationQueue.Translator.ShortName;
        _japanese = "";
        _japaneseEntries = [];
        _missingAutoTranslate = null;
        _back = "";
        _backState = TranslationState.None;

        if (draft.Direct is { } direct)
        {
            // 정형문은 받는 사람의 언어로 보이므로 뜻 확인도 하지 않는다
            _translatedFrom = korean;
            _japanese = direct;
            _japaneseEntries = draft.Entries;
            _engine = "정형문";
            SetStatus("", false);
            return;
        }

        _busy = true;
        SetStatus("번역 중…", false);
        plugin.TranslationQueue.TranslateOutgoingAsync(draft.ForTranslator).ContinueWith(t =>
            Plugin.Framework.RunOnFrameworkThread(() => OnTranslated(id, korean, draft.Entries, t)));
    }

    /// <summary>게임 스레드에서 불린다</summary>
    private void OnTranslated(int id, string korean, IReadOnlyList<AutoTranslateEntry> entries, Task<TranslationResult> t)
    {
        // 결과를 버리는 경우(그사이 입력칸을 비움)에도 '번역 중' 은 풀어야 다음 번역을 할 수 있다.
        // 번역 중에는 새 번역을 시작할 수 없으므로 여기서 풀어도 다른 번역의 상태를 건드리지 않는다
        _busy = false;
        if (id != _requestId)
            return;

        if (t.IsCompletedSuccessfully)
        {
            _translatedFrom = korean;
            (_japanese, _japaneseEntries) = AutoTranslateDictionary.Restore(t.Result.Text, entries, out var missing);
            _missingAutoTranslate = missing.Count == 0
                ? null
                : $"번역문에서 정형문 {string.Join(", ", missing.Select(m => $"「{m.Text}」"))}을(를) 찾지 못해 보낼 수 없습니다. "
                  + "Enter로 다시 번역하거나 그 정형문을 빼 주세요.";
            _engine = t.Result.Engine ?? _engine; // 예비 도구로 넘어갔으면 그 도구
            SetStatus("", false); // '번역 중…' 을 지운다. 결과는 '보낼 일본어' 줄이 보여 준다
            CheckMeaning(id, AutoTranslateMarkers.Strip(_japanese));
        }
        else if (!t.IsCanceled)
        {
            SetStatus($"번역 실패: {t.Exception?.InnerException?.Message}", true);
        }
    }

    private void CheckMeaning(int id, string japanese)
    {
        _backState = TranslationState.Pending;
        plugin.TranslationQueue.TranslateBackAsync(japanese).ContinueWith(t =>
            Plugin.Framework.RunOnFrameworkThread(() => OnMeaningChecked(id, t)));
    }

    /// <summary>게임 스레드에서 불린다</summary>
    private void OnMeaningChecked(int id, Task<TranslationResult> t)
    {
        if (id != _requestId)
            return;

        if (t.IsCompletedSuccessfully)
        {
            _back = t.Result.Text;
            _backState = TranslationState.Done;
        }
        else if (!t.IsCanceled)
        {
            _back = t.Exception?.InnerException?.Message ?? "";
            _backState = TranslationState.Failed;
        }
    }

    /// <summary>채널 목록을 그리고 고른 채널을 돌려준다. 귓속말이면 받는 사람 칸도 그린다.</summary>
    private SendChannel DrawChannelSelector(bool compact)
    {
        // 링크셸 가입·탈퇴, 게임 입력창의 채널 변경을 바로 반영하려고 매번 게임에서 읽는다
        var channels = SendChannels.Build();
        var selected = channels.FirstOrDefault(c => c.Key == _channelKey) ?? channels[0];

        // '한국어' 처럼 이름을 위 줄에 두고 그 아래에 목록 상자를 놓는다 (좁은 모양에서는 같은 줄 앞에)
        if (compact)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("채널");
            ImGui.SameLine();
        }
        else
        {
            ImGui.TextUnformatted("채널");
        }
        // 채널 이름(특히 링크셸)은 길 수 있어 지금 고른 이름에 맞춘다. 펼친 목록은 ImGui 가 내용 폭에 맞춰 넓힌다
        ImGui.SetNextItemWidth(Layout.ComboWidth([selected.Label]));
        using (var combo = ImRaii.Combo("##channel", selected.Label))
        {
            if (combo.Success)
            {
                foreach (var c in channels)
                {
                    if (ImGui.Selectable(c.Label, c.Key == selected.Key) && c.Key != selected.Key)
                    {
                        selected = c;
                        _channelKey = c.Key;
                        // 귓속말로 바꾸면 마지막으로 귓속말을 보낸 사람을 미리 채운다
                        if (c.NeedsTellTarget && _tellTarget.Length == 0)
                            _tellTarget = plugin.ChatListener.LastTellSender ?? "";
                    }
                }
            }
        }
        if (!compact)
            DrawEngineStatus(plugin.TranslationQueue);

        if (selected.NeedsTellTarget)
        {
            if (compact)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted("받는 사람");
                ImGui.SameLine();
            }
            else
            {
                ImGui.TextUnformatted("받는 사람");
            }
            ImGui.SetNextItemWidth(Layout.FitWidth(260 * ImGuiHelpers.GlobalScale));
            ImGui.InputTextWithHint("##tellTarget", "이름 성@서버", ref _tellTarget, 64);
        }
        return selected;
    }

    /// <summary>
    /// 게임의 채널 단축키를 눌렀을 때 채널을 고른다. 가입하지 않은 링크셸처럼 목록에 없는 채널은 그대로 둔다.
    /// 다음 프레임에 채널 목록 상자가 바뀐 채널을 보여 준다
    /// </summary>
    private void ApplyChannelHotkey(ChannelHotkey hotkey)
    {
        var channels = SendChannels.Build();
        switch (hotkey.Kind)
        {
            case ChannelHotkeyKind.Channel:
                if (channels.Any(c => c.Key == hotkey.ChannelKey))
                    _channelKey = hotkey.ChannelKey;
                break;
            case ChannelHotkeyKind.LinkshellCycle:
                CycleChannel(channels, "ls", hotkey.Step);
                break;
            case ChannelHotkeyKind.CrossWorldLinkshellCycle:
                CycleChannel(channels, "cwls", hotkey.Step);
                break;
            case ChannelHotkeyKind.Reply:
                CycleTellTarget(hotkey.Step);
                break;
        }
    }

    /// <summary>
    /// 키가 prefix 로 시작하는 채널(가입한 링크셸)을 차례로 넘긴다. 지금 그 종류가 아니면 첫 번째(이전 방향이면 마지막)로 간다
    /// </summary>
    private void CycleChannel(List<SendChannel> channels, string prefix, int step)
    {
        var keys = channels.Where(c => c.Key.StartsWith(prefix, StringComparison.Ordinal)).Select(c => c.Key).ToList();
        if (keys.Count == 0)
            return;
        var index = keys.IndexOf(_channelKey);
        _channelKey = index < 0
            ? step > 0 ? keys[0] : keys[^1]
            : keys[(index + step + keys.Count) % keys.Count];
    }

    /// <summary>
    /// 귓속말로 바꾸고 받는 사람을 최근 귓속말 상대로 채운다. 이미 귓속말이면 게임처럼 그 전(또는 다음) 상대로 넘긴다
    /// </summary>
    private void CycleTellTarget(int step)
    {
        var history = ChannelHotkeys.TellHistory();
        if (history.Count == 0 && plugin.ChatListener.LastTellSender is { } last)
            history.Add(last);

        var wasTell = _channelKey == SendChannel.TellKey;
        _channelKey = SendChannel.TellKey;
        if (history.Count == 0)
            return;

        var index = wasTell
            ? history.FindIndex(h => string.Equals(h, _tellTarget.Trim(), StringComparison.OrdinalIgnoreCase))
            : -1;
        _tellTarget = index < 0
            ? step > 0 ? history[0] : history[^1]
            : history[(index + step + history.Count) % history.Count];
    }

    /// <summary>
    /// 보내고 이 창의 포커스를 푼다 — 키보드가 바로 게임으로 돌아가 이동·단축키를 쓸 수 있게.
    /// 다시 쓰려면 입력칸을 누르거나 설정의 단축키를 누른다
    /// </summary>
    private void SendAndReleaseFocus(string channelKey, string prefix)
    {
        Send(channelKey, prefix);
        ReleaseFocus();
    }

    /// <summary>어느 창에도 포커스가 없게 해 키보드를 게임에 돌려준다 (입력칸도 풀린다)</summary>
    private void ReleaseFocus()
    {
        ImGuiP.FocusWindow(ImGuiWindowPtr.Null);
    }

    /// <summary>
    /// 이번 프레임에 설정의 단축키를 눌렀는지 ImGui 로 본다. 입력칸에 있는 동안은 Dalamud 가 키를 게임에 넘기지 않아
    /// 게임 쪽 키 상태(IKeyState)로는 보이지 않는다. 길게 눌러 생긴 반복 입력은 세지 않는다
    /// </summary>
    private bool HotkeyPressed() => KeyPressed(plugin.Configuration.FocusInputKey, plugin.Configuration.FocusInputModifier);

    /// <summary>
    /// 이번 프레임에 [같이 누르는 키] + [키] 를 눌렀는지 ImGui 로 본다. 같이 누르는 키는 고른 것만 눌려 있어야 한다.
    /// 키가 NO_KEY 면 늘 false
    /// </summary>
    private static bool KeyPressed(VirtualKey virtualKey, VirtualKey modifier)
    {
        if (virtualKey == VirtualKey.NO_KEY)
            return false;
        var key = ImGuiHelpers.VirtualKeyToImGuiKey(virtualKey);
        if (key == ImGuiKey.None || !ImGui.IsKeyPressed(key, false))
            return false;
        var io = ImGui.GetIO();
        return io.KeyCtrl == (modifier == VirtualKey.CONTROL)
               && io.KeyShift == (modifier == VirtualKey.SHIFT)
               && io.KeyAlt == (modifier == VirtualKey.MENU);
    }

    /// <summary>
    /// 보낸 글 자동완성 키가 같이 누르는 키 없는 Tab 인지. 그때는 정형문 Tab 과 같은 키라, 정형문 후보가 없을 때만 자동완성한다
    /// (ImGui 는 같이 누르는 키 없는 Tab 만 입력칸 콜백으로 넘긴다)
    /// </summary>
    private bool HistoryCompleteIsTab =>
        plugin.Configuration.HistoryCompleteKey == VirtualKey.TAB && plugin.Configuration.HistoryCompleteModifier == VirtualKey.NO_KEY;

    /// <summary>입력한 글로 시작하는 가장 최근 보낸 글로 입력칸을 채운다 (흐린 글자로 보이던 것)</summary>
    private void CompleteHistory(ImGuiInputTextCallbackDataPtr data)
    {
        if (_historyIndex < 0 && _history.Suggest(BufferText(data)) is { } suggestion)
            ReplaceBuffer(data, suggestion);
    }

    private void Send(string channelKey, string prefix)
    {
        var japanese = _japanese.Trim();
        var entries = _japaneseEntries;
        var korean = _translatedFrom;
        _busy = true;
        SetStatus("보내는 중…", false);
        // 받은 채팅에 돌아오는 내 글은 다시 번역하지 않고 한국어 원문을 보여 준다.
        // 돌아오는 글의 정형문은 클라이언트 언어 문구로 풀려 오므로 같은 방식으로 푼 본문으로 기억한다
        var echo = ChatSender.Build("", japanese, entries).TextValue;
        var sent = plugin.TranslationQueue.RememberSent(echo, korean);
        Plugin.Framework.RunOnFrameworkThread(() => ChatSender.Send(prefix, japanese, entries))
            .ContinueWith(t => Plugin.Framework.RunOnFrameworkThread(() => OnSent(t, sent, japanese, channelKey)));
    }

    /// <summary>게임 스레드에서 불린다</summary>
    private void OnSent(Task t, TranslationQueue.SentText sent, string japanese, string channelKey)
    {
        // 다시 옮긴 한국어가 아직 안 나왔으면 비워 남긴다 (기다리지 않고 보낼 수 있다)
        plugin.SampleLog.Outgoing(SampleLog.SendChannelName(channelKey), sent.Korean, japanese,
            _backState == TranslationState.Done ? _back : null, _engine, sent: t.Exception is null);

        if (t.Exception?.InnerException is { } e)
        {
            // 보내지 못한 글이 나중에 남이 쓴 같은 문장에 [내가 쓴 글] 로 붙지 않게 기록을 지운다
            plugin.TranslationQueue.ForgetSent(sent);
            SetStatus($"보내기 실패: {e.Message}", true);
            Plugin.Log.Warning(e, "채팅 보내기 실패");
        }
        else
        {
            // 보낸 글은 받은 채팅에 [내가 쓴 글] 로 돌아오므로 알림 줄 없이 처음 크기로 돌아간다
            _history.Add(sent.Korean);
            _historyIndex = -1;
            _koreanInput = "";
            Reset();
        }
        _busy = false;
    }

    /// <summary>번역·뜻 확인·안내가 남아 있는지</summary>
    private bool HasLeftovers => _japanese.Length > 0 || _backState != TranslationState.None || _sendStatus.Length > 0;

    /// <summary>
    /// 번역·뜻 확인·안내를 지워 처음 모양으로 돌린다. 아직 끝나지 않은 번역·뜻 확인 결과는 요청 번호로 버린다.
    /// 입력칸(_koreanInput)은 건드리지 않는다
    /// </summary>
    private void Reset()
    {
        _requestId++;
        _translatedFrom = "";
        _japanese = "";
        _japaneseEntries = [];
        _missingAutoTranslate = null;
        _back = "";
        _backState = TranslationState.None;
        SetStatus("", false);
    }

    private void SetStatus(string text, bool isError)
    {
        _sendStatusIsError = isError;
        _sendStatus = text;
    }
}
