using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace AetheryteChat;

/// <summary>채널 단축키가 하는 일</summary>
internal enum ChannelHotkeyKind
{
    /// <summary>정해진 채널로 (<see cref="ChannelHotkey.ChannelKey"/>)</summary>
    Channel,

    /// <summary>가입한 링크셸을 차례로 (<see cref="ChannelHotkey.Step"/> 방향)</summary>
    LinkshellCycle,

    /// <summary>가입한 서버 초월 링크셸을 차례로</summary>
    CrossWorldLinkshellCycle,

    /// <summary>최근 귓속말 상대에게 답장. 다시 누르면 그 전 상대로</summary>
    Reply,
}

/// <param name="ChannelKey"><see cref="ChannelHotkeyKind.Channel"/> 일 때 고를 <see cref="SendChannel.Key"/></param>
/// <param name="Step">차례로 넘길 때 방향 (1: 다음, -1: 이전)</param>
internal sealed record ChannelHotkey(ChannelHotkeyKind Kind, string ChannelKey = "", int Step = 1);

/// <summary>
/// 게임 '단축키 설정 > 채팅' 에 정해 둔 채널 단축키(예: Alt+P 파티)를 읽어, 한국어 입력칸에서도 같은 키로 채널을 바꾸게 한다.
/// 입력칸에 있는 동안은 Dalamud 가 키를 게임에 넘기지 않아 게임이 직접 채널을 바꾸지 못한다.
/// 게임 설정을 매번 읽으므로 게임에서 단축키를 바꾸면 바로 따라간다. 게임 스레드(ImGui Draw 포함)에서 부른다.
/// </summary>
internal static unsafe class ChannelHotkeys
{
    // '한 번만 그 채널로'(CMD_SAY) 와 '채널 바꾸기'(CMD_SAY_ALWAYS) 를 게임은 나누지만, 이 화면은 채널을 고르는 방식이라 둘 다 채널을 바꾼다
    private static readonly (InputId Id, ChannelHotkey Hotkey)[] Bindings = BuildBindings();

    private static (InputId, ChannelHotkey)[] BuildBindings()
    {
        var list = new List<(InputId, ChannelHotkey)>();
        void Both(InputId once, InputId always, ChannelHotkey hotkey)
        {
            list.Add((once, hotkey));
            list.Add((always, hotkey));
        }

        Both(InputId.CMD_SAY, InputId.CMD_SAY_ALWAYS, new(ChannelHotkeyKind.Channel, "say"));
        Both(InputId.CMD_PARTY, InputId.CMD_PARTY_ALWAYS, new(ChannelHotkeyKind.Channel, "party"));
        Both(InputId.CMD_ALLIANCE, InputId.CMD_ALLIANCE_ALWAYS, new(ChannelHotkeyKind.Channel, "alliance"));
        Both(InputId.CMD_YELL, InputId.CMD_YELL_ALWAYS, new(ChannelHotkeyKind.Channel, "yell"));
        Both(InputId.CMD_SHOUT, InputId.CMD_SHOUT_ALWAYS, new(ChannelHotkeyKind.Channel, "shout"));
        Both(InputId.CMD_FREECOM, InputId.CMD_FREECOM_ALWAYS, new(ChannelHotkeyKind.Channel, "fc"));
        Both(InputId.CMD_REPLY, InputId.CMD_REPLY_ALWAYS, new(ChannelHotkeyKind.Reply));
        Both(InputId.CMD_REPLY_REV, InputId.CMD_REPLY_REV_ALWAYS, new(ChannelHotkeyKind.Reply, Step: -1));

        Both(InputId.CMD_LINKSHELL, InputId.CMD_LINKSHELL_ALWAYS, new(ChannelHotkeyKind.LinkshellCycle));
        Both(InputId.CMD_LINKSHELL_REV, InputId.CMD_LINKSHELL_REV_ALWAYS, new(ChannelHotkeyKind.LinkshellCycle, Step: -1));
        Both(InputId.CMD_CWLINKSHELL, InputId.CMD_CWLINKSHELL_ALWAYS, new(ChannelHotkeyKind.CrossWorldLinkshellCycle));
        Both(InputId.CMD_CWLINKSHELL_REV, InputId.CMD_CWLINKSHELL_ALWAYS_REV,
            new(ChannelHotkeyKind.CrossWorldLinkshellCycle, Step: -1));

        InputId[] ls =
        [
            InputId.CMD_LINKSHELL_1, InputId.CMD_LINKSHELL_2, InputId.CMD_LINKSHELL_3, InputId.CMD_LINKSHELL_4,
            InputId.CMD_LINKSHELL_5, InputId.CMD_LINKSHELL_6, InputId.CMD_LINKSHELL_7, InputId.CMD_LINKSHELL_8,
        ];
        InputId[] lsAlways =
        [
            InputId.CMD_LINKSHELL_1_ALWAYS, InputId.CMD_LINKSHELL_2_ALWAYS, InputId.CMD_LINKSHELL_3_ALWAYS,
            InputId.CMD_LINKSHELL_4_ALWAYS, InputId.CMD_LINKSHELL_5_ALWAYS, InputId.CMD_LINKSHELL_6_ALWAYS,
            InputId.CMD_LINKSHELL_7_ALWAYS, InputId.CMD_LINKSHELL_8_ALWAYS,
        ];
        InputId[] cwls =
        [
            InputId.CMD_CWLINKSHELL_1, InputId.CMD_CWLINKSHELL_2, InputId.CMD_CWLINKSHELL_3, InputId.CMD_CWLINKSHELL_4,
            InputId.CMD_CWLINKSHELL_5, InputId.CMD_CWLINKSHELL_6, InputId.CMD_CWLINKSHELL_7, InputId.CMD_CWLINKSHELL_8,
        ];
        InputId[] cwlsAlways =
        [
            InputId.CMD_CWLINKSHELL_1_ALWAYS, InputId.CMD_CWLINKSHELL_2_ALWAYS, InputId.CMD_CWLINKSHELL_3_ALWAYS,
            InputId.CMD_CWLINKSHELL_4_ALWAYS, InputId.CMD_CWLINKSHELL_5_ALWAYS, InputId.CMD_CWLINKSHELL_6_ALWAYS,
            InputId.CMD_CWLINKSHELL_7_ALWAYS, InputId.CMD_CWLINKSHELL_8_ALWAYS,
        ];
        for (var i = 0; i < 8; i++)
        {
            Both(ls[i], lsAlways[i], new(ChannelHotkeyKind.Channel, $"ls{i + 1}"));
            Both(cwls[i], cwlsAlways[i], new(ChannelHotkeyKind.Channel, $"cwls{i + 1}"));
        }
        return list.ToArray();
    }

    /// <summary>이번 프레임에 누른 채널 단축키. 없으면 null. 길게 눌러 생긴 반복 입력은 세지 않는다</summary>
    public static ChannelHotkey? Pressed()
    {
        var input = UIInputData.Instance();
        if (input == null)
            return null;

        var io = ImGui.GetIO();
        foreach (var (id, hotkey) in Bindings)
        {
            var keybind = input->GetKeybind(id);
            if (keybind == null)
                continue;
            foreach (var setting in keybind->KeySettings)
            {
                if (Matches(setting, io))
                    return hotkey;
            }
        }
        return null;
    }

    private static bool Matches(KeySetting setting, ImGuiIOPtr io)
    {
        if (setting.Key == SeVirtualKey.NO_KEY)
            return false;
        var modifier = setting.KeyModifier;
        // 같이 누르는 키 없는 글자 키를 채널 단축키로 정해 두었으면 입력칸에 그 글자를 쓸 때마다 채널이 바뀌므로 건너뛴다.
        // 게임도 채팅 입력 중에는 이런 단축키를 쓰지 않는다
        if (modifier == KeyModifierFlag.None && !IsFunctionKey(setting.Key))
            return false;

        // SeVirtualKey 는 Windows 가상 키 번호와 같다
        var key = ImGuiHelpers.VirtualKeyToImGuiKey((VirtualKey)(byte)setting.Key);
        if (key == ImGuiKey.None || !ImGui.IsKeyPressed(key, false))
            return false;
        return io.KeyShift == modifier.HasFlag(KeyModifierFlag.Shift)
               && io.KeyCtrl == modifier.HasFlag(KeyModifierFlag.Ctrl)
               && io.KeyAlt == modifier.HasFlag(KeyModifierFlag.Alt);
    }

    private static bool IsFunctionKey(SeVirtualKey key) =>
        (byte)key is >= (byte)VirtualKey.F1 and <= (byte)VirtualKey.F24;

    /// <summary>
    /// 게임이 기억하는 최근 귓속말 상대 ('이름@서버' — /t 에 그대로 쓸 수 있는 형식). 가장 최근 상대가 앞에 온다.
    /// 보낸 상대와 받은 상대가 모두 들어 있다 (게임의 답장 단축키가 도는 목록)
    /// </summary>
    public static List<string> TellHistory()
    {
        var list = new List<string>();
        var module = AcquaintanceModule.Instance();
        if (module == null)
            return list;

        var count = Math.Min((int)module->NumTellHistoryEntries, module->TellHistory.Length);
        for (var i = 0; i < count; i++)
        {
            ref var entry = ref module->TellHistory[i];
            var name = entry.Name.ToString();
            if (name.Length == 0)
                continue;
            var world = entry.WorldName.ToString();
            list.Add(world.Length > 0 ? $"{name}@{world}" : name);
        }
        return list;
    }
}
