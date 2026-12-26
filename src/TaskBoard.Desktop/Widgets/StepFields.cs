using TaskBoard.Core;

namespace TaskBoard.Widgets;

/// <summary>The version box and the Scope/Code list next to the text of a step.</summary>
internal static class StepFields
{
    public static TextBox Version() => new()
    {
        MaxLength = 17, PlaceholderText = "Version", AccessibleName = "Version", BackColor = Theme.Field, ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle
    };

    public static ComboBox Kind()
    {
        var box = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, AccessibleName = "Prompt for",
            BackColor = Theme.Field, ForeColor = Theme.Text
        };
        foreach (var kind in StepPrompt.Kinds) box.Items.Add(kind);
        return box;
    }
}
