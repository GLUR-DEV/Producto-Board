namespace TaskBoard.Core;

/// <summary>Help wording shared by the Settings screen and the Offline help screen.</summary>
public static class HelpText
{
    public const string Tailscale =
        "Sync only works while:\n" +
        "\u2022 This phone has Tailscale turned on, signed in to the same account as the PC.\n" +
        "\u2022 Task Board is running on the PC, with Sync switched on in File > Sync.\n" +
        "\u2022 The tailscale serve command shown in the PC's Sync window has been run.\n" +
        "If the PC can't be reached, the app keeps your changes and syncs when it can.";
}
