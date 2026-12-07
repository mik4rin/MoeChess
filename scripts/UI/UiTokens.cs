using Godot;

namespace MoeChess.UI
{
	public static class UiTokens
	{
		public const string ThemeType = "Ui";
		public const string BgDarkest = "bg_darkest";
		public const string AccentGold = "accent_gold";
		public const string AccentGoldHover = "accent_gold_hover";
		public const string AccentGoldDim = "accent_gold_dim";
		public const string BgSurface = "bg_surface";
		public const string BgSurfaceElevated = "bg_surface_elevated";
		public const string DialogSurface = "dialog_surface";
		public const string DialogBorder = "dialog_border";
		public const string TextPrimary = "text_primary";
		public const string TextSecondary = "text_secondary";
		public const string TextMuted = "text_muted";
		public const string BorderSubtle = "border_subtle";
		public const string BorderHighlight = "border_highlight";
		public const string StatusSuccess = "status_success";
		public const string StatusDanger = "status_danger";
		public const string StatusInfo = "status_info";
		public const string PausePanel = "pause_panel";
		public const string TooltipPanel = "tooltip_panel";
		public const string Tier1 = "tier_1";
		public const string Tier2 = "tier_2";
		public const string Tier3 = "tier_3";
		public const string Tier4 = "tier_4";
		public const string Tier5 = "tier_5";
		public const string SynergyBronze = "synergy_bronze";
		public const string SynergySilver = "synergy_silver";
		public const string SynergyGold = "synergy_gold";
		public const string SpaceXs = "space_xs";
		public const string SpaceSm = "space_sm";
		public const string SpaceMd = "space_md";
		public const string SpaceLg = "space_lg";
		public const string SpaceXl = "space_xl";

		public static Color GetColor(Control _, string token) => GetColor(token);

		public static Color GetColor(string token) =>
			ThemeDB.GetProjectTheme().GetColor(token, ThemeType);

		public static StyleBox GetStyleBox(Control _, string token) =>
			ThemeDB.GetProjectTheme().GetStylebox(token, ThemeType);

		public static int GetSize(Control _, string token) =>
			ThemeDB.GetProjectTheme().GetConstant(token, ThemeType);
	}
}
