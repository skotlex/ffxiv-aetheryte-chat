namespace AetheryteChat;

/// <summary>
/// 보낸 한국어 글의 기록 (오래된 것부터). 보내기 입력칸에서 위·아래 화살표로 다시 불러오고, 입력하는 동안 자동완성 안내에 쓴다.
/// 게임·플러그인을 다시 켜도 남게 설정 파일(<see cref="Configuration.SentHistory"/>)에 둔다
/// </summary>
internal sealed class SentHistory(Configuration config)
{
    /// <summary>남겨 둘 글 수. 넘으면 오래된 것부터 지운다</summary>
    public const int MaxCount = 100;

    public IReadOnlyList<string> Items => List;

    // 설정 파일을 손으로 고쳐 null 이 되어도 쓸 수 있게
    private List<string> List => config.SentHistory ??= [];

    /// <summary>보낸 글을 맨 뒤(가장 최근)에 더한다. 같은 글이 이미 있으면 그 자리에서 빼고 뒤로 옮긴다</summary>
    public void Add(string korean)
    {
        korean = korean.Trim();
        if (korean.Length == 0)
            return;

        var list = List;
        list.Remove(korean);
        list.Add(korean);
        if (list.Count > MaxCount)
            list.RemoveRange(0, list.Count - MaxCount);
        config.Save();
    }

    /// <summary>기록을 모두 지운다 (설정의 '보낸 글 기록 지우기')</summary>
    public void Clear()
    {
        List.Clear();
        config.Save();
    }

    /// <summary>
    /// 지금까지 입력한 글로 시작하는 가장 최근의 보낸 글. 입력이 비었거나 공백뿐이면, 또는 더 이어질 글이 없으면 null
    /// </summary>
    public string? Suggest(string typed)
    {
        if (string.IsNullOrWhiteSpace(typed))
            return null;
        var list = List;
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (list[i].Length > typed.Length && list[i].StartsWith(typed, StringComparison.Ordinal))
                return list[i];
        }
        return null;
    }
}
