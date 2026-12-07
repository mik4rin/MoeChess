using System;
using System.Collections.Generic;
using Godot;

// Builds a one-time glyph atlas and metrics for batched damage numbers.
public static class DamageTextAtlas
{
	public const string GlyphChars = "0123456789!.,+-";

	public struct Glyph
	{
		public Rect2 Uv;
		public Vector2 Advance;
		public Vector2 Offset;
		public Vector2 Size;
		public int TextureIdx;
	}

	public static bool Ready { get; private set; }
	public static ImageTexture Texture { get; private set; }
	public static int AtlasWidth { get; private set; }
	public static int AtlasHeight { get; private set; }
	private static Image _atlasImage;
	public static int FontSize { get; private set; }
	public static float Ascent { get; private set; }
	public static float LineHeight { get; private set; }
	public static readonly Dictionary<char, Glyph> Glyphs = new();

	// Builds the atlas once. Returns false if the font has no glyph cache access.
	public static bool EnsureBuilt(int fontSize)
	{
		if (Ready) return true;

		Glyphs.Clear();
		Texture = null;
		Ready = false;

		Font font = ThemeDB.FallbackFont;
		FontFile ff = font as FontFile;
		if (ff == null && font is FontVariation fv)
		{
			ff = fv.BaseFont as FontFile;
		}
		if (ff == null)
		{
			GD.PrintErr($"[DamageTextAtlas] default font is {font?.GetType().Name ?? "null"}, not a FontFile; batched text disabled.");
			return false;
		}

		// Rasterize a bitmap copy when the default font uses MSDF.
		if (ff.MultichannelSignedDistanceField)
		{
			var bitmapFont = (FontFile)ff.Duplicate();
			bitmapFont.MultichannelSignedDistanceField = false;
			ff = bitmapFont;
		}

		FontSize = fontSize;
		Vector2I sizeKey = new(fontSize, 0);

		int rendered = 0;
		for (int i = 0; i < GlyphChars.Length; i++)
		{
			char c = GlyphChars[i];
			int glyph = ff.GetGlyphIndex(fontSize, c, 0);
			if (glyph == 0) continue;

			ff.RenderGlyph(0, sizeKey, glyph);

			Glyphs[c] = new Glyph
			{
				Uv = ff.GetGlyphUVRect(0, sizeKey, glyph),
				Advance = ff.GetGlyphAdvance(0, fontSize, glyph),
				Offset = ff.GetGlyphOffset(0, sizeKey, glyph),
				Size = ff.GetGlyphSize(0, sizeKey, glyph),
				TextureIdx = ff.GetGlyphTextureIdx(0, sizeKey, glyph)
			};
			rendered++;
		}

		Ascent = ff.GetCacheAscent(0, fontSize);
		LineHeight = Ascent + ff.GetCacheDescent(0, fontSize);

		int texCount = ff.GetTextureCount(0, sizeKey);
		Image img = texCount > 0 ? ff.GetTextureImage(0, sizeKey, 0) : null;
		if (img == null)
		{
			GD.PrintErr($"[DamageTextAtlas] no atlas image (texCount={texCount}); batched text disabled.");
			return false;
		}

		_atlasImage = img;
		System.GC.SuppressFinalize(img);
		AtlasWidth = img.GetWidth();
		AtlasHeight = img.GetHeight();
		img.GenerateMipmaps();
		Texture = ImageTexture.CreateFromImage(img);
		Ready = true;

		// Diagnostics (verify UV convention / cache key). One line.
		GD.Print($"[DamageTextAtlas] built font={fontSize} glyphs={rendered} atlas={img.GetWidth()}x{img.GetHeight()} format={img.GetFormat()}");
		return true;
	}
}
