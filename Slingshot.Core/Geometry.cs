namespace Slingshot.Core;

/// <summary>Point ou vecteur en coordonnées monde. En double : le solveur en dépend.</summary>
public readonly record struct Vec(double X, double Y)
{
    public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec operator *(Vec a, double k) => new(a.X * k, a.Y * k);

    public double Length => Math.Sqrt((X * X) + (Y * Y));
    public double LengthSquared => (X * X) + (Y * Y);
}

/// <summary>
/// Les trois tests de collision du jeu, tous bâtis sur la même primitive.
///
/// La leçon est revenue trois fois pendant la conception — impact sur un astre,
/// traversée d'une balise, franchissement de la porte : en simulation à pas
/// discret, on teste TOUJOURS le segment parcouru contre une forme, jamais une
/// position contre une frontière. Un satellite à 400 px/s avance de 3,3 px par
/// pas au repos, bien davantage au périastre : il traverserait une balise de
/// 15 px sans qu'aucun pas ne tombe dedans.
/// </summary>
public static class Geometry
{
    /// <summary>Distance au carré entre un point et le segment [a, b].</summary>
    public static double SegmentPointDistance2(Vec a, Vec b, Vec p)
    {
        var d = b - a;
        double l2 = d.LengthSquared;
        double t = l2 > 1e-9 ? (((p.X - a.X) * d.X) + ((p.Y - a.Y) * d.Y)) / l2 : 0.0;
        t = Math.Clamp(t, 0.0, 1.0);
        var closest = a + (d * t);
        return (p - closest).LengthSquared;
    }

    /// <summary>Le segment parcouru touche-t-il le disque ?</summary>
    public static bool SegmentHitsCircle(Vec a, Vec b, Vec centre, double radius)
        => SegmentPointDistance2(a, b, centre) <= radius * radius;

    /// <summary>
    /// Le segment franchit-il la porte verticale ? On teste le changement de signe,
    /// donc le paramètre d'interpolation est dans [0, 1] par construction : aucune
    /// extrapolation n'est possible. Sans cela, tout pas au-delà du plan produisait
    /// une extrapolation ARRIÈRE qui retombait parfois dans la bande — mesuré à
    /// 2 fausses victoires sur 60 sur un seul niveau.
    ///
    /// Les deux sens comptent : une porte franchie reste une porte franchie, et
    /// les trajectoires qui bouclent et reviennent par la droite existent bel et
    /// bien (8 sur 180 à l'échelle 1, 24 à l'échelle 3 sur le niveau Corridor).
    /// </summary>
    public static bool SegmentCrossesGate(Vec a, Vec b, Gate gate)
    {
        double d0 = a.X - gate.X, d1 = b.X - gate.X;
        if ((d0 < 0 && d1 < 0) || (d0 > 0 && d1 > 0) || (d0 == 0 && d1 == 0))
            return false;

        double t = d0 / (d0 - d1);
        double y = a.Y + (t * (b.Y - a.Y));
        return Math.Abs(y - gate.Y) <= gate.HalfHeight;
    }
}
