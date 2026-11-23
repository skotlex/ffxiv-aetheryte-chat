using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using static AetheryteChat.Windows.UiCommon;

namespace AetheryteChat.Windows;

/// <summary>
/// 설정·번역 도구·스타일 탭이 같이 쓰는 모양: 묶음 제목 줄 아래에 [이름표 (?)] [컨트롤] 두 열의 표.
/// 설명은 (?) 에 마우스를 올리면 보인다 — 설명을 모두 펼쳐 두면 컨트롤이 묻혀 찾기 어렵다
/// </summary>
internal static class SettingsForm
{
    private const string HelpMark = "(?)";

    /// <summary>묶음 제목과 그 아래 구분선. 첫 묶음이 아니면 위를 띄운다</summary>
    public static void Section(string title, bool first = false)
    {
        if (!first)
            ImGuiHelpers.ScaledDummy(10);
        ImGui.TextColored(TranslationColor, title);
        ImGui.Separator();
        ImGuiHelpers.ScaledDummy(2);
    }

    /// <summary>
    /// [이름표] [컨트롤] 두 열의 표를 연다. 이름표 열은 labels 가운데 가장 긴 것(+ (?))에 맞춘다 —
    /// 한 탭 안의 표들이 같은 labels 를 넘기면 묶음이 달라도 열이 맞는다
    /// </summary>
    public static ImRaii.TableDisposable Begin(string id, IEnumerable<string> labels)
    {
        var table = ImRaii.Table(id, 2, ImGuiTableFlags.None);
        if (table.Success)
        {
            var help = ImGui.GetStyle().ItemSpacing.X + Layout.TextWidth(HelpMark);
            var labelWidth = labels.Select(Layout.TextWidth).DefaultIfEmpty(0f).Max() + help;
            ImGui.TableSetupColumn("##label", ImGuiTableColumnFlags.WidthFixed, labelWidth);
            ImGui.TableSetupColumn("##control", ImGuiTableColumnFlags.WidthStretch);
        }
        return table;
    }

    /// <summary>표의 새 줄: 이름표와 (?) 설명(있으면)을 그리고 컨트롤 칸으로 옮긴다</summary>
    public static void Row(string label, string? help = null)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        if (help is not null)
        {
            ImGui.SameLine();
            ImGui.TextColored(DimColor, HelpMark);
            if (ImGui.IsItemHovered())
            {
                using var tooltip = ImRaii.Tooltip();
                WrappedText.Draw(help, 420 * ImGuiHelpers.GlobalScale);
            }
        }
        ImGui.TableNextColumn();
    }
}
