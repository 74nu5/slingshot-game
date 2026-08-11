using Microsoft.Xna.Framework;

using Slingshot.Core;

namespace Slingshot.Game;

/// <summary>
/// Projette le monde vers l'écran.
///
/// Deux notions distinctes qu'il ne faut jamais confondre — la conception s'y est
/// laissé prendre une fois. L'<b>aire de jeu</b> est une propriété du niveau : elle
/// définit où un tir est encore valide, donc quelles trajectoires gagnent. Le
/// <b>zoom</b> est un réglage de vue : il ne touche à rien, ni aux limites, ni à la
/// simulation, ni au solveur. Un joueur qui dézoome ne doit voir aucune valeur bouger.
/// </summary>
public sealed class Camera
{
    /// <summary>Le cadre de référence du niveau, celui que le joueur voit par défaut.</summary>
    public static readonly Vector2 ScreenRect = new((float)SlingshotBounds.Width, (float)SlingshotBounds.Height);

    /// <summary>
    /// Réglage du joueur. 1 = le cadre du niveau remplit la fenêtre.
    ///
    /// Attention au sens : c'est un facteur de CHAMP DE VISION, pas de grossissement.
    /// L'augmenter montre plus de monde, donc dézoome. La molette doit en tenir compte,
    /// sans quoi elle part à l'envers.
    /// </summary>
    public float Zoom { get; set; } = 1f;

    /// <summary>Bornes du réglage, partagées par la molette et le curseur.</summary>
    public const float ZoomMin = 1f, ZoomMax = 3f;

    /// <summary>Un cran de molette. Multiplicatif : un pas constant paraîtrait brutal en bas et inerte en haut.</summary>
    private const float ZoomStep = 1.15f;

    /// <summary>
    /// Décalage manuel du centre de vue, en unités monde. Comme le zoom, c'est un
    /// réglage de VUE : il ne touche ni aux limites, ni à la simulation, ni au solveur.
    /// </summary>
    public Vec Pan { get; set; }

    /// <summary>Revient au cadre du niveau. Appelé au chargement et par la touche 1.</summary>
    public void ResetView()
    {
        Zoom = ZoomMin;
        Pan = new Vec(0, 0);
    }

    /// <summary>
    /// Applique des crans de molette en gardant sous le curseur le point du monde qui
    /// s'y trouve.
    ///
    /// Le calcul raisonne sur le zoom VISÉ et non sur le zoom courant, qui est lissé :
    /// le point se recale donc exactement à la fin de l'animation plutôt qu'à chaque
    /// image. C'est le compromis habituel, et il est invisible sur dix images.
    /// </summary>
    public void Wheel(int notches, Vector2 at)
    {
        float before = Zoom;
        Zoom = Math.Clamp(Zoom * MathF.Pow(ZoomStep, -notches), ZoomMin, ZoomMax);
        if (Zoom == before || this.viewport.Width == 0)
            return;

        // ToWorld(s) = (s - centre) / (base / z) + cadre/2 + Pan. Égaler avant et après
        // donne directement le décalage à appliquer.
        var d = at - Middle;
        Pan += new Vec(d.X, d.Y) * ((before - Zoom) / BaseScale);
    }

    /// <summary>
    /// Suivi automatique pendant le vol : la caméra dézoome juste ce qu'il faut pour
    /// garder le satellite visible, puis revient doucement. Rapide à l'aller, lent au
    /// retour, sinon on donne le mal de mer. Le zoom manuel sert alors à EXAMINER un
    /// niveau avant de tirer, pas à rattraper un satellite perdu de vue.
    /// </summary>
    public bool Follow { get; set; } = true;

    private float current = 1f;
    private Rectangle viewport;

    public void SetViewport(Rectangle viewport) => this.viewport = viewport;

    public void Update(Vec? satellite, double areaScale)
    {
        // Le déplacement est borné à l'aire de jeu : on peut examiner n'importe quel
        // recoin, jamais perdre le niveau de vue au point de ne plus savoir revenir.
        double limit = ScreenRect.X * areaScale / 2, limitY = ScreenRect.Y * areaScale / 2;
        Pan = new Vec(Math.Clamp(Pan.X, -limit, limit), Math.Clamp(Pan.Y, -limitY, limitY));

        float wanted = Zoom;

        if (Follow && satellite is { } s)
        {
            // Mesuré depuis le centre de VUE, décalage compris : le suivi doit garder le
            // satellite dans ce qu'on regarde, pas dans ce qu'on regarderait sans avoir
            // déplacé la caméra.
            float needed = 1.15f * MathF.Max(
                (float)Math.Abs(s.X - (ScreenRect.X / 2) - Pan.X) / (ScreenRect.X / 2),
                (float)Math.Abs(s.Y - (ScreenRect.Y / 2) - Pan.Y) / (ScreenRect.Y / 2));
            wanted = MathF.Max(wanted, needed);
        }

        wanted = MathF.Min(wanted, (float)areaScale + 0.6f);

        float rate = wanted > this.current ? 0.10f : 0.05f;
        this.current += (wanted - this.current) * rate;
        if (MathF.Abs(wanted - this.current) < 0.004f)
            this.current = wanted;
    }

    public float Current => this.current;

    /// <summary>Milieu de la vue, en pixels écran.</summary>
    private Vector2 Middle => new(this.viewport.X + (this.viewport.Width / 2f), this.viewport.Y + (this.viewport.Height / 2f));

    /// <summary>Échelle à zoom 1 — le facteur qui fait entrer le cadre du niveau dans la fenêtre.</summary>
    private float BaseScale => MathF.Min(this.viewport.Width / ScreenRect.X, this.viewport.Height / ScreenRect.Y);

    /// <summary>Échelle monde → pixels écran, en préservant les proportions.</summary>
    public float Scale => BaseScale / this.current;

    /// <summary>Le point du monde affiché au milieu de la vue.</summary>
    private Vec ViewCentre => new((ScreenRect.X / 2) + Pan.X, (ScreenRect.Y / 2) + Pan.Y);

    public Vector2 ToScreen(Vec world)
    {
        float k = Scale;
        var c = ViewCentre;
        return Middle + new Vector2((float)(world.X - c.X) * k, (float)(world.Y - c.Y) * k);
    }

    public Vec ToWorld(Vector2 screen)
    {
        float k = Scale;
        var d = screen - Middle;
        var c = ViewCentre;
        return new Vec((d.X / k) + c.X, (d.Y / k) + c.Y);
    }

    /// <summary>Épaisseur en pixels écran, quel que soit le zoom.</summary>
    public float Px(float pixels) => pixels;
}
