using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Slingshot.Game;

/// <summary>Un rectangle en coordonnées de toile virtuelle.</summary>
public readonly record struct Box(float X, float Y, float W, float H)
{
    public float Right => X + W;
    public float Bottom => Y + H;
    public Vector2 Min => new(X, Y);
    public Vector2 Max => new(X + W, Y + H);
    public Vector2 Centre => new(X + W / 2, Y + H / 2);
    public Vector2 LeftMiddle => new(X, Y + H / 2);
    public Vector2 RightMiddle => new(X + W, Y + H / 2);

    public bool Contains(Vector2 p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;
    public Box Inset(float d) => new(X + d, Y + d, W - 2 * d, H - 2 * d);
    public Box Row(int index, float height, float gap = 0)
        => new(X, Y + index * (height + gap), W, height);
}

/// <summary>Position de défilement d'une grille, conservée par l'appelant.</summary>
public sealed class Scroll { public float Offset; }

/// <summary>
/// Les six primitives : libellé, bouton, interrupteur, curseur, grille défilante,
/// modale. En mode IMMÉDIAT — un écran est une fonction appelée à chaque image, qui
/// dessine et retourne les interactions.
///
/// Le mode retenu n'est pas un détail de goût. Une interface « retenue », avec son
/// arbre de widgets persistants et ses abonnements, obligerait à synchroniser en
/// permanence l'état des widgets avec celui du jeu, pour sept écrans qui ne changent
/// jamais de structure. En immédiat il n'y a aucun état à synchroniser, aucun cycle
/// de vie, aucune fuite — c'est ce qui permet à « minimal » de le rester quand on
/// ajoutera l'écran des aides au troisième mois.
///
/// Le dessin est différé par couches : une modale déclarée en premier — pour capter
/// l'entrée avant tout le reste — est tout de même peinte par-dessus.
/// </summary>
public sealed class Ui(ShapeBatch shapes, PixelFont font)
{
    private static readonly Color Ink = new(219, 228, 243);
    private static readonly Color Dim = new(139, 154, 181);
    private static readonly Color Line = new(43, 58, 85);
    private static readonly Color Accent = new(94, 234, 212);
    private static readonly Color PanelFill = new(13, 20, 34);
    private static readonly Color Veil = new(4, 6, 12, 200);

    /// <summary>Largeur réservée à la barre de défilement, à droite des cases.</summary>
    private const float Gutter = 11;

    private readonly List<(int layer, Action draw)> _queue = [];

    private Vector2 _mouse;
    private bool _down, _wasDown;
    private int _wheel, _lastWheel;
    private int _layer;
    private bool _blocked;
    private bool _claimed;

    /// <summary>Vrai pendant qu'une modale capte l'entrée : les autres widgets s'inhibent.</summary>
    public bool Blocked => _blocked;

    /// <summary>
    /// Vrai si le pointeur est sur un élément d'interface — widget ou simple panneau.
    /// Le jeu s'en sert pour ne PAS interpréter le clic comme un geste de visée : sans
    /// cette question, cliquer un bouton du panneau latéral relâche le glisser dans le
    /// monde et déclenche un tir, ce qui est le pire des défauts d'entrée puisqu'il
    /// punit le joueur pour avoir utilisé l'interface.
    ///
    /// Un panneau opaque compte, même sans widget dessous : ce qu'on ne voit pas ne
    /// peut pas être visé.
    /// </summary>
    public bool Hovered => _claimed;

    /// <summary>Réserve une zone à l'interface pour l'image en cours.</summary>
    private void Claim(Box box)
    {
        if (box.Contains(_mouse)) _claimed = true;
    }

    public void Begin(MouseState mouse, Matrix screenToCanvas)
    {
        var p = Vector2.Transform(new Vector2(mouse.X, mouse.Y), screenToCanvas);
        _mouse = p;
        _wasDown = _down;
        _down = mouse.LeftButton == ButtonState.Pressed;
        _lastWheel = _wheel;
        _wheel = mouse.ScrollWheelValue;
        _layer = 0;
        _blocked = false;
        _claimed = false;
        _queue.Clear();
    }

    public void End()
    {
        foreach (var (_, draw) in _queue.OrderBy(q => q.layer)) draw();
        _queue.Clear();
    }

    private void Push(Action draw) => _queue.Add((_layer, draw));
    private bool Released => _wasDown && !_down;
    private float WheelDelta => (_wheel - _lastWheel) / 120f;

    // ───────────────────────────── 1 · libellé ─────────────────────────────

    public void Label(Vector2 at, string text, int scale = 1, Color? colour = null)
    {
        var c = colour ?? Ink;
        Push(() => font.Draw(text, at, scale, c));
    }

    public void LabelCentred(Box box, string text, int scale = 1, Color? colour = null)
    {
        var c = colour ?? Ink;
        Push(() => font.DrawCentred(text, box.Centre, scale, c));
    }

    public void LabelRight(Box box, string text, int scale = 1, Color? colour = null)
    {
        var c = colour ?? Dim;
        Push(() => font.DrawRight(text, box.RightMiddle, scale, c));
    }

    // ───────────────────────────── 2 · bouton ─────────────────────────────

    public bool Button(Box box, string label, bool enabled = true, int scale = 1)
    {
        Claim(box);
        bool hot = !_blocked && enabled && box.Contains(_mouse);
        bool clicked = hot && Released;

        var border = !enabled ? Line : hot ? Accent : new Color(61, 81, 119);
        var text = !enabled ? Line : hot ? Accent : Ink;
        var fill = hot && _down ? new Color(34, 48, 79) : new Color(24, 34, 58);

        Push(() =>
        {
            shapes.FillBox(box.Min, box.Max, fill);
            shapes.Rect(box.Min, box.Max, border, 1.5f);
            font.DrawCentred(label, box.Centre, scale, text);
        });

        return clicked;
    }

    // ─────────────────────────── 3 · interrupteur ───────────────────────────

    public bool Toggle(Box box, string label, bool value, int scale = 1)
    {
        Claim(box);
        bool hot = !_blocked && box.Contains(_mouse);
        if (hot && Released) value = !value;

        float side = box.H - 6;
        var knob = new Box(box.X + 3, box.Y + 3, side, side);
        bool on = value;

        Push(() =>
        {
            shapes.Rect(knob.Min, knob.Max, on ? Accent : new Color(61, 81, 119), 1.2f);
            if (on) shapes.FillBox(knob.Inset(3).Min, knob.Inset(3).Max, Accent);
            font.DrawLeft(label, new Vector2(knob.Right + 8, box.Centre.Y), scale, hot ? Accent : Ink);
        });

        return value;
    }

    // ───────────────────────────── 4 · curseur ─────────────────────────────

    public float Slider(Box box, string label, float value, float min, float max, string? unit = null, int scale = 1)
    {
        Claim(box);
        var track = new Box(box.X, box.Bottom - 7, box.W, 3);
        bool hot = !_blocked && box.Contains(_mouse);

        if (hot && _down)
        {
            float t = Math.Clamp((_mouse.X - track.X) / track.W, 0f, 1f);
            value = min + t * (max - min);
        }

        float ratio = max > min ? Math.Clamp((value - min) / (max - min), 0f, 1f) : 0f;
        var knobCentre = new Vector2(track.X + ratio * track.W, track.Y + 1.5f);
        string shown = unit is null ? value.ToString("0.##") : $"{value:0.##} {unit}";

        Push(() =>
        {
            font.DrawLeft(label, new Vector2(box.X, box.Y + 6), scale, Dim);
            font.DrawRight(shown, new Vector2(box.Right, box.Y + 6), scale, Accent);
            shapes.FillBox(track.Min, track.Max, new Color(43, 58, 85));
            shapes.FillBox(track.Min, new Vector2(knobCentre.X, track.Bottom), Accent);
            shapes.Disc(knobCentre, hot ? 7f : 5f, Accent);
        });

        return value;
    }

    // ─────────────────────── 5 · grille défilante ───────────────────────

    /// <summary>
    /// Rend les cellules VISIBLES seulement. Une campagne de soixante niveaux ne tient
    /// pas à l'écran, et rien ne justifie de dessiner ce qu'on ne voit pas.
    /// </summary>
    public IEnumerable<(int Index, Box Cell)> Grid(
        Box area, int count, int columns, float cellHeight, Scroll scroll, float gap = 6)
    {
        Claim(area);
        int rows = (count + columns - 1) / columns;
        float content = rows * (cellHeight + gap) - gap;
        float maxOffset = MathF.Max(0, content - area.H);

        // La barre a besoin d'une gouttière à elle. Sans cela elle est peinte au bord
        // droit de la zone, donc SOUS la dernière colonne de cases, et n'apparaît plus
        // que dans les interstices entre rangées — un pointillé au lieu d'une barre.
        // Le défaut ne se voit qu'une fois la grille remplie, d'où la capture.
        float gutter = content > area.H ? Gutter : 0;
        float cellWidth = (area.W - gutter - gap * (columns - 1)) / columns;

        if (!_blocked && area.Contains(_mouse))
            scroll.Offset = Math.Clamp(scroll.Offset - WheelDelta * (cellHeight + gap), 0, maxOffset);
        else
            scroll.Offset = Math.Clamp(scroll.Offset, 0, maxOffset);

        var box = area;
        Push(() =>
        {
            shapes.Rect(box.Min, box.Max, Line, 1.2f);
            if (content > box.H)
            {
                float barHeight = MathF.Max(24, box.H * box.H / content);
                float travel = (box.H - barHeight) * (maxOffset > 0 ? scroll.Offset / maxOffset : 0);
                float x = box.Right - Gutter / 2 - 2;
                shapes.FillBox(new Vector2(x, box.Y), new Vector2(x + 4, box.Bottom), Line);
                shapes.FillBox(new Vector2(x, box.Y + travel),
                               new Vector2(x + 4, box.Y + travel + barHeight), Dim);
            }
        });

        for (int i = 0; i < count; i++)
        {
            float x = area.X + (i % columns) * (cellWidth + gap);
            float y = area.Y + (i / columns) * (cellHeight + gap) - scroll.Offset;
            if (y + cellHeight < area.Y || y > area.Bottom) continue;
            yield return (i, new Box(x, y, cellWidth, cellHeight));
        }
    }

    /// <summary>Une case de grille : même comportement qu'un bouton, présentation dense.</summary>
    public bool Tile(Box box, string title, string subtitle, Color accent, bool selected)
    {
        Claim(box);
        bool hot = !_blocked && box.Contains(_mouse);
        bool clicked = hot && Released;

        Push(() =>
        {
            shapes.FillBox(box.Min, box.Max, selected ? new Color(20, 40, 52) : new Color(10, 17, 32));
            shapes.Rect(box.Min, box.Max, selected || hot ? Accent : Line, selected ? 1.8f : 1f);
            font.DrawCentred(title, box.Centre - new Vector2(0, 8), 2, Ink);
            font.DrawCentred(subtitle, box.Centre + new Vector2(0, 8), 1, accent);
        });

        return clicked;
    }

    // ───────────────────────────── 6 · modale ─────────────────────────────

    /// <summary>
    /// À déclarer EN PREMIER dans l'image : elle capte l'entrée avant tout le reste et
    /// inhibe les autres widgets. Le dessin étant différé par couches, elle est malgré
    /// tout peinte au-dessus. Rend l'indice du choix cliqué, ou -1.
    /// </summary>
    public int Modal(Box canvas, string title, string message, params string[] choices)
    {
        _blocked = true;
        _claimed = true;
        _layer = 100;

        var box = new Box(canvas.Centre.X - 190, canvas.Centre.Y - 80, 380, 160);
        int chosen = -1;

        Push(() =>
        {
            shapes.FillBox(canvas.Min, canvas.Max, Veil);
            shapes.FillBox(box.Min, box.Max, PanelFill);
            shapes.Rect(box.Min, box.Max, Accent, 1.3f);
            font.DrawCentred(title, new Vector2(box.Centre.X, box.Y + 30), 2, Accent);
            font.DrawCentred(message, new Vector2(box.Centre.X, box.Y + 68), 1, Ink);
        });

        _layer = 101;
        float width = (box.W - 32 - 10 * (choices.Length - 1)) / MathF.Max(1, choices.Length);
        for (int i = 0; i < choices.Length; i++)
        {
            var slot = new Box(box.X + 16 + i * (width + 10), box.Bottom - 48, width, 32);

            // Les boutons de la modale ne sont pas inhibés : c'est elle qui inhibe.
            bool hot = slot.Contains(_mouse);
            if (hot && Released) chosen = i;

            var b = slot;
            bool h = hot;
            string label = choices[i];
            Push(() =>
            {
                shapes.FillBox(b.Min, b.Max, h && _down ? new Color(34, 48, 79) : new Color(24, 34, 58));
                shapes.Rect(b.Min, b.Max, h ? Accent : new Color(61, 81, 119), 1.2f);
                font.DrawCentred(label, b.Centre, 1, h ? Accent : Ink);
            });
        }

        _layer = 0;
        return chosen;
    }

    // ───────────────────────────── décor ─────────────────────────────

    public void Panel(Box box, string? title = null)
    {
        Claim(box);
        Push(() =>
        {
            shapes.FillBox(box.Min, box.Max, PanelFill);
            shapes.Rect(box.Min, box.Max, Line, 1f);
            if (title is not null) font.Draw(title, box.Min + new Vector2(10, 9), 1, Dim);
        });
    }

    public void Separator(Box box)
        => Push(() => shapes.Line(box.LeftMiddle, box.RightMiddle, Line, 1f));

    /// <summary>Une étoile, gagnée ou non. Dessinée, pas écrite : voir <see cref="ShapeBatch.Star"/>.</summary>
    public void Star(Vector2 centre, float radius, Color colour, bool filled)
        => Push(() => shapes.Star(centre, radius, colour, filled));

    /// <summary>Un voile, pour poser un écran par-dessus le jeu sans le masquer.</summary>
    public void Shade(Box box, Color colour)
        => Push(() => shapes.FillBox(box.Min, box.Max, colour));

    /// <summary>Une jauge pleine à <paramref name="ratio"/>, débordement compris.</summary>
    public void Gauge(Box box, float ratio, Color colour)
    {
        float filled = box.W * Math.Clamp(ratio, 0, 1);
        var over = ratio > 1 ? new Color(251, 113, 133) : colour;

        Push(() =>
        {
            shapes.FillBox(box.Min, box.Max, Line);
            shapes.FillBox(box.Min, new Vector2(box.X + filled, box.Bottom), over);
        });
    }
}



