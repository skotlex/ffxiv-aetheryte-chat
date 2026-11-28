using System.Text.RegularExpressions;
using Lumina.Data;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;

namespace AetheryteChat;

/// <summary>
/// 자동 번역 정형문 하나. <see cref="Group"/>·<see cref="Key"/> 로 보내면 받는 사람 화면에는 그 사람의 언어로 보인다.
/// </summary>
/// <param name="Group">Completion 시트의 묶음 번호</param>
/// <param name="Key">묶음 안의 문구면 Completion 행 번호, 다른 시트(기술·탈것 등)를 가리키는 묶음이면 그 시트의 행 번호</param>
/// <param name="Text">게임 클라이언트 언어의 문구 (한글패치를 쓰면 한국어)</param>
/// <param name="Japanese">일본어 문구. 번역기에 정형문 자리를 알려 줄 때 쓴다</param>
/// <param name="Category">묶음 이름 (【】 를 뺀 것)</param>
internal sealed record AutoTranslateEntry(uint Group, uint Key, string Text, string Japanese, string Category);

/// <summary>
/// 글 속의 정형문 표시. 게임과 같은 기호(U+E040·U+E041, 게임 기호 폰트의 초록 화살표)로 정형문 문구를 감싼다.
/// 입력칸·보낼 일본어 모두 이 표시를 쓰고, 표시의 차례대로 <see cref="AutoTranslateEntry"/> 목록과 짝짓는다
/// </summary>
internal static class AutoTranslateMarkers
{
    public const char Open = '';
    public const char Close = '';

    public static string Wrap(string text) => $"{Open}{text}{Close}";

    public static bool Contains(string text) => text.Contains(Open) || text.Contains(Close);

    /// <summary>표시 기호를 걷어 문구만 남긴다 (뜻 확인 번역에 넘길 때)</summary>
    public static string Strip(string text) => text.Replace(Open.ToString(), "").Replace(Close.ToString(), "");

    /// <summary>
    /// 받은 글을 정형문 자리에 따라 나눈 것. 정형문은 게임 클라이언트 언어(한글패치면 한국어)로 들어와 번역할 필요가 없다
    /// </summary>
    /// <param name="Head">글 앞에 붙은 정형문들 (표시와 공백까지 원문 그대로). 번역기에 넘기지 않는다</param>
    /// <param name="Body">번역기에 넘길 가운데 글. 그 안의 정형문은 앞뒤 말과 이어지는 경우(던전 이름에 조사가 붙는 등)가 있어
    /// 표시만 걷고 문구는 남겨 맥락으로 쓴다</param>
    /// <param name="Tail">글 뒤에 붙은 정형문들. 번역기에 넘기지 않는다</param>
    /// <param name="BodyTokens">가운데 글 속 정형문 (표시 안의 원문 그대로)</param>
    private sealed record Layout(string Head, string Body, string Tail, List<string> BodyTokens);

    /// <summary>
    /// 받은 글을 나눈다. 앞뒤 정형문 가운데 홀로 선 것(<see cref="StandsAlone"/>)만 번역에서 뺀다 — 이름처럼 옆 말과
    /// 이어지는 정형문을 빼면 「に行きませんか」만 번역해 뜻이 흐려진다. 정형문이 없거나 표시가 깨졌거나 번역할 글이 없으면 null
    /// </summary>
    private static Layout? LayOut(string message)
    {
        if (!Contains(message) || Split(message) is not { } parts)
            return null;

        var first = 0;
        while (first < parts.Count && (IsBlank(parts[first]) || parts[first].IsToken && StandsAlone(parts, first, leading: true)))
            first++;
        var last = parts.Count - 1;
        while (last > first && (IsBlank(parts[last]) || parts[last].IsToken && StandsAlone(parts, last, leading: false)))
            last--;
        var middle = parts.Skip(first).Take(last - first + 1).ToList();
        if (!middle.Any(p => !p.IsToken && !IsBlank(p)))
            return null;

        static string Raw(IEnumerable<(string Text, bool IsToken)> ps) =>
            string.Concat(ps.Select(p => p.IsToken ? Wrap(p.Text) : p.Text));

        // 가운데 글 앞뒤의 공백은 앞뒤 정형문 쪽에 붙여 원문 간격을 지킨다 (정형문 표시 안의 공백은 그 정형문 몫이다)
        var lead = middle[0].IsToken ? "" : middle[0].Text[..(middle[0].Text.Length - middle[0].Text.TrimStart().Length)];
        var trail = middle[^1].IsToken ? "" : middle[^1].Text[middle[^1].Text.TrimEnd().Length..];
        var head = Raw(parts.Take(first)) + lead;
        var tail = trail + Raw(parts.Skip(last + 1));
        var body = string.Concat(middle.Select(p => p.Text)).Trim();
        return new Layout(head, body, tail, [.. middle.Where(p => p.IsToken).Select(p => p.Text)]);
    }

    private static bool IsBlank((string Text, bool IsToken) part) => !part.IsToken && string.IsNullOrWhiteSpace(part.Text);

    /// <summary>
    /// 앞(뒤)에 붙은 정형문이 옆 글과 떨어진 한 마디인지. 문구가 문장 부호로 끝나거나(「수고하셨습니다.」 같은 인사),
    /// 이어지는 글이 문장 부호에서 갈라지면(「ありがとう！」 뒤) 홀로 선 것으로 본다
    /// </summary>
    private static bool StandsAlone(List<(string Text, bool IsToken)> parts, int index, bool leading)
    {
        static bool IsMark(char c) => char.IsPunctuation(c) || char.IsSymbol(c);

        var phrase = parts[index].Text.Trim();
        if (phrase.Length > 0 && IsMark(phrase[^1]))
            return true;
        var neighbor = leading ? index + 1 : index - 1;
        if (neighbor < 0 || neighbor >= parts.Count)
            return true;
        if (parts[neighbor].IsToken)
            return false;
        var text = parts[neighbor].Text.Trim();
        return text.Length == 0 || IsMark(leading ? text[0] : text[^1]);
    }

    /// <summary>
    /// 받은 글을 번역기에 넘길 글로 바꾼다. 앞뒤에 붙은 정형문은 빼고, 가운데 정형문은 표시만 걷는다
    /// (표시는 게임 기호 폰트의 사용자 정의 영역 글자라 번역기가 지워 버린다). 번역 뒤 <see cref="Rewrap"/> 으로 되살린다
    /// </summary>
    public static string ForTranslator(string message) =>
        !Contains(message) ? message : LayOut(message)?.Body ?? Strip(message).Trim();

    /// <summary>
    /// 받은 글의 번역 결과에 정형문을 원문처럼 되살린다. 앞뒤 정형문은 원문 그대로 붙이고, 가운데 정형문은 번역 결과에서
    /// 문구를 찾아 표시로 감싼다. 번역기가 가운데 문구를 바꿔 찾지 못하면 감싸지 않고 둔다.
    /// 앞에서부터 이어 찾고, 없으면 처음부터 다시 찾는다 (번역기가 차례를 바꿨을 수 있어)
    /// </summary>
    public static string Rewrap(string original, string translated)
    {
        if (LayOut(original) is not { } layout)
            return translated;
        translated = Strip(translated).Trim();

        var found = new List<(int Start, int Length, string Token)>();
        var from = 0;
        foreach (var token in layout.BodyTokens)
        {
            var phrase = token.Trim();
            if (phrase.Length == 0)
                continue;
            var index = FindFree(translated, phrase, from, found);
            if (index < 0)
                index = FindFree(translated, phrase, 0, found);
            if (index < 0)
                continue;
            found.Add((index, phrase.Length, token));
            from = index + phrase.Length;
        }

        found.Sort((a, b) => a.Start.CompareTo(b.Start));
        var result = new System.Text.StringBuilder(layout.Head);
        var pos = 0;
        foreach (var (start, length, token) in found)
        {
            result.Append(translated, pos, start - pos);
            result.Append(Wrap(token)); // 원문의 표시 안 공백까지 그대로 — 원문 줄과 같게 보이게
            pos = start + length;
        }
        result.Append(translated, pos, translated.Length - pos);
        result.Append(layout.Tail);
        return result.ToString();
    }

    /// <summary>이미 찾은 자리와 겹치지 않는 첫 위치</summary>
    private static int FindFree(string text, string value, int from, List<(int Start, int Length, string Token)> taken)
    {
        for (var index = text.IndexOf(value, from, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(value, index + 1, StringComparison.Ordinal))
        {
            if (!taken.Any(t => index < t.Start + t.Length && t.Start < index + value.Length))
                return index;
        }
        return -1;
    }

    /// <summary>
    /// 글을 보통 글과 정형문으로 나눈다. 정형문은 표시 안의 문구다. 짝이 맞지 않는 표시가 있으면 null
    /// (입력칸에서 화살표 하나만 지운 경우)
    /// </summary>
    public static List<(string Text, bool IsToken)>? Split(string text)
    {
        var parts = new List<(string, bool)>();
        var start = 0;
        var inToken = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c != Open && c != Close)
                continue;
            if ((c == Open) == inToken)
                return null;
            if (i > start || inToken)
                parts.Add((text[start..i], inToken));
            inToken = c == Open;
            start = i + 1;
        }
        if (inToken)
            return null;
        if (start < text.Length)
            parts.Add((text[start..], false));
        return parts;
    }
}

/// <summary>
/// 보낼 한국어를 번역 전에 정형문과 나눈 것.
/// </summary>
/// <param name="Entries">입력에 든 정형문 (나온 차례)</param>
/// <param name="ForTranslator">번역기에 넘길 글. 정형문 자리에 일본어 문구를 넣어, 번역 결과에서 다시 찾는다</param>
/// <param name="Direct">정형문과 기호·공백뿐이라 번역할 필요가 없으면 바로 보낼 일본어 (정형문 표시 포함). 아니면 null</param>
internal sealed record AutoTranslateDraft(IReadOnlyList<AutoTranslateEntry> Entries, string ForTranslator, string? Direct);

/// <summary>
/// 게임 데이터의 자동 번역 정형문 목록. 게임처럼 입력한 말로 후보를 찾는다.
/// 게임 클라이언트 언어(한글패치를 쓰면 영어 자리에 한국어가 들어 있다)로 찾고, 번역용으로 일본어 문구도 같이 읽어 둔다.
/// 읽은 뒤에는 게임 스레드에서만 쓴다
/// </summary>
internal sealed partial class AutoTranslateDictionary
{
    private readonly List<(AutoTranslateEntry Entry, string Normalized)> _entries;
    private readonly Dictionary<string, AutoTranslateEntry> _byText = new(StringComparer.Ordinal);

    // 같은 문구가 여러 묶음에 있으면(일반 기술과 PvP 기술 등) 마지막으로 목록에서 고른 것을 쓴다
    private readonly Dictionary<string, AutoTranslateEntry> _chosen = new(StringComparer.Ordinal);

    private AutoTranslateDictionary(List<AutoTranslateEntry> entries)
    {
        _entries = entries.Select(e => (e, Normalize(e.Text))).ToList();
        foreach (var e in entries)
            _byText.TryAdd(e.Text, e);
    }

    public int Count => _entries.Count;

    /// <summary>
    /// 게임 데이터에서 정형문을 읽는다. 오래 걸릴 수 있어 백그라운드에서 부른다.
    /// </summary>
    /// <param name="language">찾을 때 쓸 언어 (게임 클라이언트 언어)</param>
    public static AutoTranslateDictionary Load(ExcelModule excel, Language language)
    {
        var sheet = excel.GetSheet<Completion>(language);
        var japanese = excel.GetSheet<Completion>(Language.Japanese);
        var categories = new Dictionary<uint, string>();
        var entries = new List<AutoTranslateEntry>();

        foreach (var row in sheet)
        {
            // 0 번 묶음은 게임의 후보 목록에 나오지 않는 행들이다
            if (row.Group == 0)
                continue;
            var lookup = row.LookupTable.ExtractText();
            var text = Clean(row.Text);

            // '@' 는 묶음 이름 행, 빈 것은 그 묶음의 문구, 그 밖은 다른 시트를 가리키는 묶음 (이름 행이 곧 묶음 이름)
            if (lookup == "@")
            {
                categories[row.Group] = StripBrackets(text);
                continue;
            }
            if (lookup.Length == 0)
            {
                if (text.Length == 0)
                    continue;
                var ja = japanese.GetRowOrDefault(row.RowId) is { } jaRow ? Clean(jaRow.Text) : "";
                entries.Add(new AutoTranslateEntry(row.Group, row.RowId, text, ja.Length > 0 ? ja : text,
                    categories.GetValueOrDefault(row.Group, "")));
                continue;
            }

            var (sheetName, ids) = ParseLookup(lookup);
            var names = SheetNames(excel, sheetName, language);
            var jaNames = SheetNames(excel, sheetName, Language.Japanese);
            if (names is null || jaNames is null)
                continue; // 모르는 시트
            var category = StripBrackets(text);
            foreach (var id in ids ?? names.AllIds())
            {
                var name = names.Get(id);
                if (string.IsNullOrEmpty(name))
                    continue;
                var ja = jaNames.Get(id);
                entries.Add(new AutoTranslateEntry(row.Group, id, name, string.IsNullOrEmpty(ja) ? name : ja, category));
            }
        }
        return new AutoTranslateDictionary(entries);
    }

    /// <summary>
    /// 입력한 말로 후보를 찾는다. 그 말로 시작하는 문구를 먼저, 그 말이 들어 있는 문구를 뒤에 둔다.
    /// 공백과 대소문자는 가리지 않는다. 묶음 차례(게임의 목록 차례)를 따른다
    /// </summary>
    /// <param name="prefixOnly">그 말로 시작하는 문구만 찾는다</param>
    public List<AutoTranslateEntry> Search(string query, int max, bool prefixOnly = false)
    {
        var q = Normalize(query);
        if (q.Length == 0)
            return [];
        var prefix = new List<AutoTranslateEntry>();
        var contains = new List<AutoTranslateEntry>();
        foreach (var (entry, normalized) in _entries)
        {
            if (normalized.StartsWith(q, StringComparison.Ordinal))
                prefix.Add(entry);
            else if (!prefixOnly && normalized.Contains(q, StringComparison.Ordinal))
                contains.Add(entry);
        }
        return [.. prefix.Concat(contains).Take(max)];
    }

    /// <summary>입력칸의 정형문 문구로 정형문을 찾는다 (보낸 글 기록에서 불러온 것도)</summary>
    public AutoTranslateEntry? Find(string text) =>
        _chosen.GetValueOrDefault(text) ?? _byText.GetValueOrDefault(text);

    /// <summary>목록에서 고른 정형문을 기억해, 같은 문구가 여러 묶음에 있을 때 그것을 쓴다</summary>
    public void Remember(AutoTranslateEntry entry) => _chosen[entry.Text] = entry;

    /// <summary>
    /// 보낼 한국어를 정형문과 나눈다. 정형문이 없으면 그대로 번역하면 된다.
    /// 문제가 있으면(표시가 깨졌거나 모르는 문구) 이유를 error 에 담고 null 을 돌려준다
    /// </summary>
    public static AutoTranslateDraft? Prepare(string korean, AutoTranslateDictionary? dictionary, out string? error)
    {
        error = null;
        if (!AutoTranslateMarkers.Contains(korean))
            return new AutoTranslateDraft([], korean, null);

        var parts = AutoTranslateMarkers.Split(korean);
        if (parts is null)
        {
            error = "정형문 표시가 깨졌습니다. 정형문을 지우고 다시 넣어 주세요.";
            return null;
        }
        if (dictionary is null)
        {
            error = "정형문 목록을 아직 읽는 중입니다. 잠시 뒤 다시 해 주세요.";
            return null;
        }

        var entries = new List<AutoTranslateEntry>();
        var forTranslator = new System.Text.StringBuilder();
        var direct = new System.Text.StringBuilder();
        var hasWords = false;
        foreach (var (text, isToken) in parts)
        {
            if (!isToken)
            {
                forTranslator.Append(text);
                direct.Append(text);
                hasWords |= text.Any(char.IsLetterOrDigit);
                continue;
            }
            if (dictionary.Find(text) is not { } entry)
            {
                error = $"정형문 「{text}」을(를) 찾지 못했습니다. 지우고 다시 넣어 주세요.";
                return null;
            }
            entries.Add(entry);
            forTranslator.Append(entry.Japanese);
            direct.Append(AutoTranslateMarkers.Wrap(entry.Japanese));
        }
        return new AutoTranslateDraft(entries, forTranslator.ToString(), hasWords ? null : direct.ToString());
    }

    /// <summary>
    /// 번역 결과에서 정형문의 일본어 문구를 찾아 정형문 표시로 감싼다. 번역기가 차례를 바꿨을 수 있어
    /// 앞에서부터 이어 찾고, 없으면 처음부터 다시 찾는다. 돌려주는 목록은 결과 속 표시의 차례다.
    /// 찾지 못한 정형문이 있으면 missing 에 그 문구를 담는다 (그 정형문은 빠진 채로 돌려준다)
    /// </summary>
    public static (string Text, List<AutoTranslateEntry> Entries) Restore(
        string translated, IReadOnlyList<AutoTranslateEntry> entries, out List<AutoTranslateEntry> missing)
    {
        missing = [];
        var found = new List<(int Start, int Length, AutoTranslateEntry Entry)>();
        var from = 0;
        foreach (var entry in entries)
        {
            var index = FindFree(translated, entry.Japanese, from, found);
            if (index < 0)
                index = FindFree(translated, entry.Japanese, 0, found);
            if (index < 0)
            {
                missing.Add(entry);
                continue;
            }
            found.Add((index, entry.Japanese.Length, entry));
            from = index + entry.Japanese.Length;
        }

        found.Sort((a, b) => a.Start.CompareTo(b.Start));
        var result = new System.Text.StringBuilder();
        var pos = 0;
        foreach (var (start, length, _) in found)
        {
            result.Append(translated, pos, start - pos);
            result.Append(AutoTranslateMarkers.Wrap(translated.Substring(start, length)));
            pos = start + length;
        }
        result.Append(translated, pos, translated.Length - pos);
        return (result.ToString(), found.Select(f => f.Entry).ToList());
    }

    /// <summary>이미 정형문으로 찾은 자리와 겹치지 않는 첫 위치</summary>
    private static int FindFree(string text, string value, int from, List<(int Start, int Length, AutoTranslateEntry Entry)> taken)
    {
        if (value.Length == 0)
            return -1;
        for (var index = text.IndexOf(value, from, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(value, index + 1, StringComparison.Ordinal))
        {
            if (!taken.Any(t => index < t.Start + t.Length && t.Start < index + value.Length))
                return index;
        }
        return -1;
    }

    private static string Normalize(string text) =>
        new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();

    private static string Clean(ReadOnlySeString text) => text.ExtractText().Trim();

    private static string StripBrackets(string text) => text.Trim('【', '】').Trim();

    /// <summary>
    /// 'Action[9-9,15-17,…]' 같은 가리키는 표를 시트 이름과 행 번호로 푼다. 범위가 없으면(Race 등) 행 번호는 null — 시트 전체.
    /// 'col-1'·'noun' 처럼 숫자 범위가 아닌 항목은 열 지정이라 건너뛴다
    /// </summary>
    internal static (string Sheet, List<uint>? Ids) ParseLookup(string lookup)
    {
        var bracket = lookup.IndexOf('[');
        if (bracket < 0)
            return (lookup.Trim(), null);
        var sheet = lookup[..bracket].Trim();
        var body = lookup[(bracket + 1)..].TrimEnd(']');
        var ids = new List<uint>();
        foreach (var item in body.Split(','))
        {
            var m = RangePattern().Match(item.Trim());
            if (!m.Success)
                continue;
            var first = uint.Parse(m.Groups[1].Value);
            var last = m.Groups[2].Success ? uint.Parse(m.Groups[2].Value) : first;
            for (var id = first; id <= last; id++)
                ids.Add(id);
        }
        return (sheet, ids);
    }

    [GeneratedRegex(@"^(\d+)(?:-(\d+))?$")]
    private static partial Regex RangePattern();

    private sealed record SheetText(Func<uint, string?> Get, Func<IEnumerable<uint>> AllIds);

    /// <summary>정형문이 가리키는 시트에서 이름 열을 읽는 방법. 모르는 시트면 null</summary>
    private static SheetText? SheetNames(ExcelModule excel, string sheet, Language language) => sheet switch
    {
        "Action" => Names<Lumina.Excel.Sheets.Action>(excel, language, r => r.Name),
        "ActionComboRoute" => Names<ActionComboRoute>(excel, language, r => r.Name),
        "BuddyAction" => Names<BuddyAction>(excel, language, r => r.Name),
        "ClassJob" => Names<ClassJob>(excel, language, r => r.Name),
        "Companion" => Names<Companion>(excel, language, r => r.Singular),
        "CraftAction" => Names<CraftAction>(excel, language, r => r.Name),
        "GeneralAction" => Names<GeneralAction>(excel, language, r => r.Name),
        "GuardianDeity" => Names<GuardianDeity>(excel, language, r => r.Name),
        "MainCommand" => Names<MainCommand>(excel, language, r => r.Name),
        "MKDSupportJob" => Names<MKDSupportJob>(excel, language, r => r.Name),
        "Mount" => Names<Mount>(excel, language, r => r.Singular),
        "Pet" => Names<Pet>(excel, language, r => r.Name),
        "PetAction" => Names<PetAction>(excel, language, r => r.Name),
        "PetMirage" => Names<PetMirage>(excel, language, r => r.Name),
        "PlaceName" => Names<PlaceName>(excel, language, r => r.Name),
        "Race" => Names<Race>(excel, language, r => r.Masculine),
        "TextCommand" => Names<TextCommand>(excel, language, r => r.Command),
        "Tribe" => Names<Tribe>(excel, language, r => r.Masculine),
        "Weather" => Names<Weather>(excel, language, r => r.Name),
        _ => null,
    };

    private static SheetText Names<T>(ExcelModule excel, Language language, Func<T, ReadOnlySeString> name)
        where T : struct, IExcelRow<T>
    {
        var sheet = excel.GetSheet<T>(language);
        return new SheetText(
            id => sheet.GetRowOrDefault(id) is { } row ? Clean(name(row)) : null,
            () => sheet.Select(r => r.RowId));
    }
}
