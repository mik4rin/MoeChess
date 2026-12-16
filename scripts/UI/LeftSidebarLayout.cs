using System;
using System.Collections.Generic;
using Godot;

namespace MoeChess.UI;

public readonly record struct SidebarMetrics
{
    public float Scale { get; init; }
    public float IconSize { get; init; }
    public float LeftMargin { get; init; }
    public float ContainerGap { get; init; }
    public float TopGap { get; init; }
    public float PanelPadding { get; init; }
    public float CellGap { get; init; }
    public float HeaderHeight { get; init; }
    public float HeaderGap { get; init; }
    public int ItemVisibleRows { get; init; }
    public int ShardSlotGap { get; init; }
    public float ItemWidth { get; init; }
    public float SynergyWidth { get; init; }
    public float SynergyRowHeight { get; init; }
    public float SynergyRowGap { get; init; }
    public float SynergyPageButtonHeight { get; init; }
    public float BodyHeight { get; init; }
    public float ShardWidth { get; init; }
    public float ShardHeight { get; init; }
    public float ShardTop { get; init; }
    public float BodyTop { get; init; }
    public int HeaderFontSize { get; init; }
    public int CounterFontSize { get; init; }
    public int SynergyCountFontSize { get; init; }
    public int SynergyNameFontSize { get; init; }
    public int SynergyDetailFontSize { get; init; }
    public int TooltipTitleFontSize { get; init; }
    public int TooltipBodyFontSize { get; init; }
    public int TooltipSmallFontSize { get; init; }
    public int MiniUnitIconPx { get; init; }
    public float TooltipWidth { get; init; }
    public float UnitTooltipWidth { get; init; }
    public Rect2 ShardRect => new(LeftMargin, ShardTop, ShardWidth, ShardHeight);
    public Rect2 ItemRect => new(LeftMargin, BodyTop, ItemWidth, BodyHeight);
    public Rect2 SynergyRect => new(LeftMargin + ItemWidth + ContainerGap, BodyTop, SynergyWidth, BodyHeight);
}

public static class LeftSidebarLayout
{
    public static float CurrentIconSize { get; private set; } = 36f;
    public static readonly Color PanelBg = new(0.06f, 0.07f, 0.10f, 0.94f);
    public static readonly Color PanelBorder = new(0.66f, 0.56f, 0.34f, 0.85f);
    public static readonly Color DividerColor = new(0.72f, 0.62f, 0.42f, 0.45f);
    private static readonly Dictionary<(string Path, int Px), Texture2D> CrispUnitIcons = new();

    public static SidebarMetrics Compute(Vector2 viewportSize)
    {
        float scale = Mathf.Clamp(Mathf.Min(viewportSize.X / 1920f, viewportSize.Y / 1080f), 0.70f, 1.35f);
        float iconSize = Mathf.Round(36f * scale);
        float leftMargin = Mathf.Round(20f * scale);
        float panelPadding = Mathf.Round(6f * scale);
        float cellGap = Mathf.Round(5f * scale);
        float containerGap = Mathf.Round(6f * scale);
        float topGap = Mathf.Round(6f * scale);
        float headerHeight = Mathf.Round(18f * scale);
        float headerGap = Mathf.Round(4f * scale);
        float itemWidth = 2f * panelPadding + iconSize;
        float itemOverhead = 2f * panelPadding + headerHeight + headerGap;
        int itemVisibleRows = Math.Max(1, Mathf.FloorToInt((viewportSize.Y * 0.50f - itemOverhead + cellGap) / (iconSize + cellGap)));
        float bodyHeight = Mathf.Round(itemOverhead + itemVisibleRows * iconSize + (itemVisibleRows - 1) * cellGap);
        float synergyWidth = Mathf.Round(146f * scale);
        float synergyRowHeight = Mathf.Round(iconSize + 6f * scale);
        float synergyRowGap = Mathf.Round(4f * scale);
        float synergyPageButtonHeight = Mathf.Round(20f * scale);
        float shardWidth = itemWidth + containerGap + synergyWidth;
        float shardHeight = Mathf.Round(iconSize + 2f * panelPadding);
        int shardSlotGap = Math.Max(4, Mathf.FloorToInt((shardWidth - 2f * panelPadding - 4f * iconSize - 1f) / 4f));
        float shardTop = Mathf.Round((viewportSize.Y - (shardHeight + topGap + bodyHeight)) * 0.5f);
        float bodyTop = shardTop + shardHeight + topGap;
        var metrics = new SidebarMetrics
        {
            Scale = scale,
            IconSize = iconSize,
            LeftMargin = leftMargin,
            ContainerGap = containerGap,
            TopGap = topGap,
            PanelPadding = panelPadding,
            CellGap = cellGap,
            HeaderHeight = headerHeight,
            HeaderGap = headerGap,
            ItemVisibleRows = itemVisibleRows,
            ShardSlotGap = shardSlotGap,
            ItemWidth = itemWidth,
            SynergyWidth = synergyWidth,
            SynergyRowHeight = synergyRowHeight,
            SynergyRowGap = synergyRowGap,
            SynergyPageButtonHeight = synergyPageButtonHeight,
            BodyHeight = bodyHeight,
            ShardWidth = shardWidth,
            ShardHeight = shardHeight,
            ShardTop = shardTop,
            BodyTop = bodyTop,
            HeaderFontSize = Mathf.Max(10, Mathf.RoundToInt(11f * scale)),
            CounterFontSize = Mathf.Max(9, Mathf.RoundToInt(11f * scale)),
            SynergyCountFontSize = Mathf.Max(11, Mathf.RoundToInt(14f * scale)),
            SynergyNameFontSize = Mathf.Max(10, Mathf.RoundToInt(12f * scale)),
            SynergyDetailFontSize = Mathf.Max(9, Mathf.RoundToInt(10f * scale)),
            TooltipTitleFontSize = Mathf.Max(12, Mathf.RoundToInt(15f * scale)),
            TooltipBodyFontSize = Mathf.Max(10, Mathf.RoundToInt(12f * scale)),
            TooltipSmallFontSize = Mathf.Max(9, Mathf.RoundToInt(11f * scale)),
            MiniUnitIconPx = Mathf.Max(24, Mathf.RoundToInt(34f * scale)),
            TooltipWidth = Mathf.Round(304f * scale),
            UnitTooltipWidth = Mathf.Round(210f * scale)
        };
        CurrentIconSize = metrics.IconSize;
        return metrics;
    }

    public static StyleBoxFlat CreateSidebarPanelStyle(int margin) => new()
    {
        BgColor = PanelBg, BorderColor = PanelBorder,
        BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
        ContentMarginLeft = margin, ContentMarginRight = margin, ContentMarginTop = margin, ContentMarginBottom = margin,
        CornerRadiusTopLeft = 0, CornerRadiusTopRight = 0, CornerRadiusBottomLeft = 0, CornerRadiusBottomRight = 0
    };

    public static StyleBoxFlat CreateTooltipStyle(Control owner)
    {
        var style = (StyleBoxFlat)UiTokens.GetStyleBox(owner, UiTokens.TooltipPanel).Duplicate();
        style.ContentMarginLeft = style.ContentMarginRight = 12f;
        style.ContentMarginTop = style.ContentMarginBottom = 10f;
        style.CornerRadiusTopLeft = style.CornerRadiusTopRight = style.CornerRadiusBottomLeft = style.CornerRadiusBottomRight = 0;
        return style;
    }

    public static void FitTooltipPanel(PanelContainer panel, float width)
    {
        panel.AnchorLeft = panel.AnchorTop = panel.AnchorRight = panel.AnchorBottom = 0f;
        panel.GrowHorizontal = Control.GrowDirection.End;
        panel.GrowVertical = Control.GrowDirection.End;
        panel.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        panel.CustomMinimumSize = new Vector2(width, 0f);
        panel.CustomMaximumSize = new Vector2(width, 16384f);
        panel.Size = new Vector2(width, 0f);
        panel.ResetSize();
        float fitHeight = Mathf.Max(28f, Mathf.Ceil(panel.GetCombinedMinimumSize().Y));
        panel.Size = new Vector2(width, fitHeight);
    }

    public static Texture2D GetCrispUnitIcon(string iconPath, int targetPx)
    {
        if (CrispUnitIcons.TryGetValue((iconPath, targetPx), out var cached)) return cached;
        if (!MoeChess.Common.ResourceCache.Exists(iconPath)) return null;
        var sourceTex = GD.Load<Texture2D>(iconPath);
        using var srcImg = sourceTex?.GetImage();
        if (srcImg == null) return sourceTex;
        using var img = (Image)srcImg.Duplicate();
        if (img.IsCompressed()) img.Decompress();
        int side = Math.Min(img.GetWidth(), img.GetHeight());
        int ox = (img.GetWidth() - side) / 2;
        int oy = (img.GetHeight() - side) / 2;
        using var cropped = img.GetRegion(new Rect2I(ox, oy, side, side));
        cropped.Resize(targetPx, targetPx, Image.Interpolation.Lanczos);
        var tex = ImageTexture.CreateFromImage(cropped);
        CrispUnitIcons[(iconPath, targetPx)] = tex;
        return tex;
    }
}
