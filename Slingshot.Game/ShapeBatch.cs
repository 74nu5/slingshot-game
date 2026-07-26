using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Slingshot.Game;

/// <summary>
/// Traits, disques et halos à partir de deux textures fabriquées au démarrage.
///
/// MonoGame ne fournit aucune primitive de dessin, et le pipeline de contenu n'est pas
/// nécessaire ici : un pixel blanc suffit pour les traits, un disque dégradé pour tout
/// le reste. Zéro fichier à cuire, zéro friction MGCB entre les trois systèmes
/// d'exploitation.
/// </summary>
public sealed class ShapeBatch : IDisposable
{
    private const int DiscSize = 256;

    private readonly SpriteBatch _batch;
    private readonly Texture2D _pixel;
    private readonly Texture2D _disc;   // disque plein, bord adouci
    private readonly Texture2D _halo;   // dégradé radial, pour les champs de gravité

    public ShapeBatch(GraphicsDevice device, SpriteBatch batch)
    {
        _batch = batch;

        _pixel = new Texture2D(device, 1, 1);
        _pixel.SetData([Color.White]);

        _disc = Radial(device, edge => edge <= 1f ? MathF.Min(1f, (1f - edge) * DiscSize / 3f) : 0f);
        _halo = Radial(device, edge => edge <= 1f ? MathF.Pow(1f - edge, 2.2f) : 0f);
    }

    private static Texture2D Radial(GraphicsDevice device, Func<float, float> alphaAt)
    {
        var data = new Color[DiscSize * DiscSize];
        float centre = (DiscSize - 1) / 2f;

        for (int y = 0; y < DiscSize; y++)
        for (int x = 0; x < DiscSize; x++)
        {
            float dx = (x - centre) / centre, dy = (y - centre) / centre;
            float a = Math.Clamp(alphaAt(MathF.Sqrt(dx * dx + dy * dy)), 0f, 1f);
            data[y * DiscSize + x] = new Color(a, a, a, a);
        }

        var tex = new Texture2D(device, DiscSize, DiscSize);
        tex.SetData(data);
        return tex;
    }

    public void Line(Vector2 a, Vector2 b, Color colour, float thickness = 1.5f)
    {
        var d = b - a;
        float length = d.Length();
        if (length < 0.01f) return;

        _batch.Draw(_pixel, a, null, colour, MathF.Atan2(d.Y, d.X),
            new Vector2(0, 0.5f), new Vector2(length, thickness), SpriteEffects.None, 0f);
    }

    public void Polyline(ReadOnlySpan<Vector2> points, Color colour, float thickness = 1.5f)
    {
        for (int i = 1; i < points.Length; i++) Line(points[i - 1], points[i], colour, thickness);
    }

    public void Disc(Vector2 centre, float radius, Color colour)
        => _batch.Draw(_disc, centre, null, colour, 0f,
            new Vector2(DiscSize / 2f), radius * 2f / DiscSize, SpriteEffects.None, 0f);

    public void Halo(Vector2 centre, float radius, Color colour)
        => _batch.Draw(_halo, centre, null, colour, 0f,
            new Vector2(DiscSize / 2f), radius * 2f / DiscSize, SpriteEffects.None, 0f);

    public void Ring(Vector2 centre, float radius, Color colour, float thickness = 2f, int segments = 40)
    {
        float step = MathF.Tau / segments;
        var previous = centre + new Vector2(radius, 0);
        for (int i = 1; i <= segments; i++)
        {
            var next = centre + new Vector2(MathF.Cos(i * step), MathF.Sin(i * step)) * radius;
            Line(previous, next, colour, thickness);
            previous = next;
        }
    }

    /// <summary>
    /// L'étoile à cinq branches — le symbole central du jeu, et la seule forme qui
    /// méritait d'être dessinée plutôt qu'écrite. Le glyphe <c>*</c> de la police 5×7
    /// est lisible à hauteur de texte et devient une barre informe dès qu'on l'agrandit :
    /// une récompense qu'on ne reconnaît pas n'en est pas une.
    /// </summary>
    public void Star(Vector2 centre, float radius, Color colour, bool filled)
    {
        const int Points = 5;
        float inner = radius * 0.44f;

        Span<Vector2> outline = stackalloc Vector2[Points * 2 + 1];
        for (int i = 0; i <= Points * 2; i++)
        {
            float angle = -MathF.PI / 2 + i * MathF.PI / Points;
            float r = i % 2 == 0 ? radius : inner;
            outline[i] = centre + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r;
        }

        if (filled) Disc(centre, inner * 1.12f, colour);
        Polyline(outline, colour, filled ? radius * 0.16f : radius * 0.09f);
    }

    public void FillBox(Vector2 min, Vector2 max, Color colour)
    {
        var size = max - min;
        if (size.X <= 0 || size.Y <= 0) return;
        _batch.Draw(_pixel, min, null, colour, 0f, Vector2.Zero, size, SpriteEffects.None, 0f);
    }

    public void Rect(Vector2 min, Vector2 max, Color colour, float thickness = 1.5f)
    {
        var tr = new Vector2(max.X, min.Y);
        var bl = new Vector2(min.X, max.Y);
        Line(min, tr, colour, thickness);
        Line(tr, max, colour, thickness);
        Line(max, bl, colour, thickness);
        Line(bl, min, colour, thickness);
    }

    public void Dispose()
    {
        _pixel.Dispose();
        _disc.Dispose();
        _halo.Dispose();
    }
}
