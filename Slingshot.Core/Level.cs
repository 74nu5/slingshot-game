namespace Slingshot.Core;

/// <summary>
/// Un astre. Sa position passe par <see cref="PositionAt"/> plutôt que par un champ
/// nu : aujourd'hui elle retourne une constante, le jour où les orbites scriptées
/// arriveront rien d'autre ne changera dans le moteur ni dans le solveur.
/// </summary>
public sealed record Body(Vec Centre, double Radius, double Density)
{
    public Vec PositionAt(double time) => Centre;

    /// <summary>Masse précalculée : elle est lue des millions de fois par le solveur.</summary>
    public double MassFor(PhysicsProfile profile) => profile.Mass switch
    {
        MassModel.Volume => Density * (4.0 / 3.0) * Math.PI * Radius * Radius * Radius / 60.0,
        _ => Density * Math.PI * Radius * Radius
    };
}

/// <summary>La cible : une porte verticale vue de côté, franchie dans les deux sens.</summary>
public readonly record struct Gate(double X, double Y, double HalfHeight);

/// <summary>
/// Un anneau à traverser. Les trois visibles sont posés sur la route élégante,
/// la cachée sur une route d'un autre bassin.
/// </summary>
public readonly record struct Beacon(Vec Centre, double Radius = 15.0);

/// <summary>Les quatre étoiles d'un niveau.</summary>
[Flags]
public enum Stars
{
    None = 0,
    Arrival = 1,
    Speed = 2,
    Beacons = 4,
    Hidden = 8
}

/// <summary>
/// La fiche du niveau, produite par le solveur à la cuisson et jamais recalculée
/// à l'exécution. Deux notes indépendantes, et les trois axes qui les fondent.
/// </summary>
public sealed record Rating(
    int Precision,      // P — marge de visée, en pixels de souris
    int Intuition,      // I — écart angulaire au tir direct
    int Readability,    // L — concentration des solutions en une route
    int BeaconRoute,    // Cb — complexité de la route des 3 balises
    int HiddenRoute,    // Cc — complexité de la route cachée
    string Family)      // DIRECTE | FRONDE | DOUBLE-FRONDE | ALLER-RETOUR [+RASANTE]
{
    /// <summary>
    /// Difficulté pour TERMINER. L'axe le pire domine délibérément : une somme
    /// pondérée autorise la compensation par construction, et repondérer n'y change
    /// rien — mesuré, 16 paires compensées quels que soient les poids. Faire dominer
    /// le pire axe l'élimine et divise par deux la sensibilité au maillage.
    /// </summary>
    public double ToFinish
    {
        get
        {
            int worst = Math.Max(Precision, Math.Max(Intuition, Readability));
            double mean = (Precision + Intuition + Readability) / 3.0;
            return Math.Round((0.6 * worst) + (0.4 * mean), 2);
        }
    }

    /// <summary>
    /// Difficulté pour COMPLÉTER. Les étoiles balises et cachée ont une tolérance
    /// quasi constante — ~2 px sur tous les niveaux mesurés — ce n'est donc pas elle
    /// qui les distingue, mais la complexité de la route à concevoir.
    /// </summary>
    public int ToComplete => Math.Max(BeaconRoute, HiddenRoute);
}

/// <summary>
/// Un niveau et tout ce que la cuisson a calculé. Le jeu lit, il ne recalcule pas :
/// une grille plus grossière élirait une autre route et donnerait un autre par.
/// </summary>
public sealed record Level(
    int PhysicsVersion,
    int Band,                  // 1..6 — pilote le bornage des routes d'étoiles
    IReadOnlyList<Body> Bodies,
    Vec Launcher,
    Gate Target,
    IReadOnlyList<Beacon> Visible,   // exactement 3
    Beacon? Hidden,                  // tous les niveaux n'en ont pas
    double Par,                      // meilleur temps de vol, en secondes
    Rating Difficulty)
{
    /// <summary>Marge accordée à l'étoile de vitesse au-dessus du par.</summary>
    public const double SpeedMargin = 1.35;

    public bool Accepts(PhysicsProfile profile) => profile.Version == PhysicsVersion;

    /// <summary>
    /// Identité stable d'un niveau, dérivée de sa GÉOMÉTRIE et non de son rang dans la
    /// banque. La sauvegarde s'y réfère : un rang change dès qu'on insère un niveau, et
    /// les étoiles se retrouveraient alors attribuées au voisin. Dérivée de la géométrie,
    /// la clé a en prime la bonne propriété de rupture — si un niveau est modifié, il
    /// devient un autre niveau et son résultat n'est pas repris à tort.
    ///
    /// Empreinte maison plutôt que <c>GetHashCode</c>, dont le résultat est randomisé
    /// par processus : une clé de sauvegarde doit survivre au redémarrage.
    /// </summary>
    public string Id
    {
        get
        {
            ulong h = 14695981039346656037UL;   // FNV-1a 64 bits
            void Mix(double v)
            {
                long q = (long)Math.Round(v * 100);   // au centième de pixel
                for (int i = 0; i < 8; i++, q >>= 8)
                {
                    h ^= (byte)q;
                    h *= 1099511628211UL;
                }
            }

            Mix(Launcher.X);
            Mix(Launcher.Y);
            Mix(Target.X);
            Mix(Target.Y);
            Mix(Target.HalfHeight);
            foreach (var b in Bodies)
            {
                Mix(b.Centre.X);
                Mix(b.Centre.Y);
                Mix(b.Radius);
                Mix(b.Density);
            }
            foreach (var v in Visible)
            {
                Mix(v.Centre.X);
                Mix(v.Centre.Y);
            }
            if (Hidden is { } hb)
            {
                Mix(hb.Centre.X);
                Mix(hb.Centre.Y);
            }

            return h.ToString("x16");
        }
    }
}
