using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace AetheryteChat;

/// <summary>
/// 게임 채팅으로 글을 보낸다. Dalamud 에는 보내기 API 가 없어, 채팅 입력창에서 Enter 를 누를 때와 같은
/// <c>UIModule.ProcessChatBoxEntry</c> 를 부른다. 사용자가 버튼을 눌렀을 때만 쓴다.
/// 글 속의 정형문 표시(<see cref="AutoTranslateMarkers"/>)는 차례대로 entries 의 자동 번역 코드로 바꿔 보낸다
/// </summary>
internal static class ChatSender
{
    // 게임 채팅 입력창의 바이트 한도
    private const int MaxBytes = 500;

    // 글자·숫자·기호·CJK·자동 번역 문구 등 채팅 입력창이 허용하는 것만 남긴다
    private const AllowedEntities Allowed =
        AllowedEntities.UppercaseLetters | AllowedEntities.LowercaseLetters | AllowedEntities.Numbers |
        AllowedEntities.SpecialCharacters | AllowedEntities.CharacterList | AllowedEntities.OtherCharacters |
        AllowedEntities.Payloads | AllowedEntities.Unknown9 | AllowedEntities.CJK;

    /// <summary>채널 명령(<c>/p</c>, <c>/t 이름@서버</c> …)과 본문을 이어 실제로 입력창에 들어갈 한 줄을 만든다.</summary>
    /// <param name="prefix">빈 문자열이면 게임 입력창의 현재 채널로 간다 (자동)</param>
    public static string BuildLine(string prefix, string text) =>
        prefix.Length == 0 ? text.Trim() : $"{prefix} {text.Trim()}";

    /// <summary>보낼 수 없는 글이면 이유를, 보낼 수 있으면 null 을 돌려준다.</summary>
    public static string? Validate(string prefix, string text, IReadOnlyList<AutoTranslateEntry> entries)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "빈 글은 보낼 수 없습니다.";
        if (text.Contains('\n') || text.Contains('\r'))
            return "줄바꿈은 보낼 수 없습니다.";
        if (text.TrimStart().StartsWith('/'))
            return "명령어(/…)는 보낼 수 없습니다. 채널은 목록에서 골라 주세요.";
        if (AutoTranslateMarkers.Split(text) is not { } parts || parts.Count(p => p.IsToken) != entries.Count)
            return "정형문 표시가 맞지 않습니다. 다시 번역해 주세요.";

        var bytes = Build(prefix, text, entries).Encode().Length;
        if (bytes > MaxBytes)
            return $"너무 깁니다 (채널 명령 포함 {bytes}바이트, 한도 {MaxBytes}바이트).";
        return null;
    }

    /// <summary>
    /// 보낼 한 줄을 SeString 으로 만든다. <see cref="Validate"/> 를 통과한 글이어야 한다.
    /// prefix 를 비우면 받은 채팅에 돌아올 본문과 같아, 내가 보낸 글을 알아보는 데 쓴다 (정형문은 클라이언트 언어 문구로 보인다)
    /// </summary>
    public static SeString Build(string prefix, string text, IReadOnlyList<AutoTranslateEntry> entries)
    {
        var builder = new SeStringBuilder();
        var index = 0;
        foreach (var (part, isToken) in AutoTranslateMarkers.Split(BuildLine(prefix, text)) ?? [])
        {
            if (!isToken)
            {
                builder.AddText(part);
                continue;
            }
            var entry = entries[index++];
            builder.Add(new AutoTranslatePayload(entry.Group, entry.Key));
        }
        return builder.Build();
    }

    /// <summary>게임 스레드에서 호출해야 한다 (<c>IFramework.RunOnFrameworkThread</c>).</summary>
    public static unsafe void Send(string prefix, string text, IReadOnlyList<AutoTranslateEntry> entries)
    {
        if (Validate(prefix, text, entries) is { } error)
            throw new InvalidOperationException(error);

        var bytes = Build(prefix, text, entries).Encode();
        var str = Utf8String.FromSequence(bytes);
        try
        {
            str->SanitizeString(Allowed, null);
            if (!str->AsSpan().SequenceEqual(bytes))
                throw new InvalidOperationException($"게임이 허용하지 않는 글자가 들어 있습니다. 정리 후: {str->ToString()}");

            UIModule.Instance()->ProcessChatBoxEntry(str, IntPtr.Zero, false);
        }
        finally
        {
            str->Dtor(true);
        }
    }
}
