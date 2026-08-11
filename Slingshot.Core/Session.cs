namespace Slingshot.Core;

/// <summary>
/// Une tentative passée, conservée pour être affichée en fantôme.
///
/// Elle porte l'angle et la puissance qui l'ont produite, et pas seulement son tracé :
/// la trajectoire dit ce qui s'est passé, ces deux nombres disent avec quelle entrée.
/// Sans eux, comparer sa dixième tentative à sa troisième reste une comparaison de
/// formes, alors que ce que le joueur doit corriger est un geste.
/// </summary>
public sealed record Ghost(IReadOnlyList<Vec> Path, ShotOutcome Outcome, double Angle, double Power);

/// <summary>Une marque de sonar : le point d'approche minimale de la balise cachée.</summary>
public readonly record struct Ping(Vec At, double Distance);

/// <summary>
/// L'état d'un niveau en cours. Sans dépendance au moteur de rendu : c'est ce qui
/// permet de la tester, et c'est là que vit tout ce qui n'est pas du dessin.
///
/// La trajectoire est calculée ENTIÈREMENT au moment du tir, puis rejouée image par
/// image. Trois conséquences : la relance est instantanée puisqu'il n'y a rien à
/// défaire, l'accélération du temps ne change rien au résultat, et la prévisualisation
/// emprunte exactement le même code que le tir réel — c'est la condition pour que le
/// par calculé à la cuisson soit réellement atteignable.
/// </summary>
public sealed class Session(Level level, PhysicsProfile profile)
{
    /// <summary>
    /// Le joueur voit 1,5 s de vol. Tout le jeu tient dans le dosage de cette valeur :
    /// à 0 s il tâtonne à l'aveugle, à 20 s la trajectoire complète résout le niveau
    /// à sa place et il ne reste qu'une recherche par dichotomie.
    /// </summary>
    public const double PreviewSeconds = 1.5;

    /// <summary>Assez pour lire l'éventail des essais, pas assez pour brouiller l'écran.</summary>
    public const int MaxGhosts = 6;

    /// <summary>
    /// Portée du sonar de la balise cachée. Elle ne peut pas être devinée : la révéler
    /// serait la donner, ne rien dire la rendrait introuvable. Chaque tir qui passe à
    /// moins de cette distance laisse une marque permanente à son point d'approche
    /// minimale — le joueur triangule, ce qui est un jeu, au lieu de ratisser.
    /// </summary>
    public const double SonarRange = 115.0;

    /// <summary>En deçà, le temps ralentit : c'est la définition du frôlement.</summary>
    public const double GrazeRadii = 1.5;

    private readonly Integrator integrator = new(profile);
    private readonly List<Ghost> ghosts = [];
    private readonly List<Vec> path = [];
    private readonly List<Ping> pings = [];

    public Level Level { get; } = level;
    public PhysicsProfile Profile { get; } = profile;

    public double AimAngle { get; private set; }
    public double AimPower { get; private set; } = 240;

    /// <summary>
    /// L'angle et la puissance du DERNIER tir parti — pas ceux de la visée en cours.
    ///
    /// Les fantômes montrent la forme de chaque essai, jamais l'entrée qui l'a produite.
    /// Sans ces deux nombres, le joueur ne peut pas raisonner « la même chose, dix de
    /// moins » : il ne peut que retâtonner à l'œil, ce que les fantômes étaient
    /// précisément censés lui épargner.
    /// </summary>
    public double LastAngle { get; private set; }
    public double LastPower { get; private set; }

    public bool InFlight { get; private set; }
    public int FlightIndex { get; private set; }
    public ShotResult? LastResult { get; private set; }

    /// <summary>Étoiles du dernier tir. Les quatre sont indépendantes.</summary>
    public Stars LastStars { get; private set; }

    /// <summary>
    /// Meilleur résultat jamais atteint, étoile par étoile. Elles s'accumulent sur des
    /// tirs différents : le joueur n'a pas à tout réussir d'un coup, ce qui serait
    /// contradictoire — le tir rapide et le tir élégant ne sont jamais le même.
    /// </summary>
    public Stars Earned { get; private set; }

    public int Attempts { get; private set; }

    public IReadOnlyList<Ghost> Ghosts => this.ghosts;
    public IReadOnlyList<Vec> Path => this.path;

    /// <summary>Marques laissées par les tirs passés près de la balise cachée.</summary>
    public IReadOnlyList<Ping> Pings => this.pings;

    /// <summary>
    /// Vrai si une aide a servi sur ce niveau. Le résultat est alors plafonné à
    /// l'étoile d'arrivée : les trois autres restent gagnables plus tard, sans aide.
    /// </summary>
    public bool Assisted { get; private set; }

    public void UseAid() => Assisted = true;

    /// <summary>Balises déjà traversées par le tir en cours, allumées au passage.</summary>
    public bool[] BeaconsLit { get; private set; } = new bool[4];

    /// <summary>
    /// La balise cachée a été traversée au moins une fois — et le reste.
    ///
    /// Contrairement à <see cref="BeaconsLit"/>, ceci ne se réinitialise pas au tir
    /// suivant. L'étoile exige de traverser la balise ET d'atteindre la porte dans le
    /// même tir : un joueur qui la découvre au douzième essai mais s'écrase juste après
    /// devrait sinon la re-chercher entièrement. Or la difficulté de cette étoile a été
    /// mesurée, et c'est la COMPLEXITÉ DE LA ROUTE, pas la recherche — la tolérance est
    /// de ~2 px sur tous les niveaux. La révéler après passage ne touche donc à aucune
    /// des difficultés que le document mesure ; la cacher à nouveau n'ajouterait que du
    /// travail déjà fait.
    /// </summary>
    public bool HiddenFound { get; private set; }

    /// <summary>Rouvre une découverte faite lors d'une partie précédente.</summary>
    public void RestoreHiddenFound() => HiddenFound = true;

    /// <summary>Indice de trajectoire auquel chaque balise s'allume, -1 si jamais.</summary>
    private readonly int[] litAt = [-1, -1, -1, -1];

    public Vec Satellite => this.path.Count == 0
        ? Level.Launcher
        : this.path[Math.Min(FlightIndex, this.path.Count - 1)];

    /// <summary>
    /// Vitesse SIMULÉE, en pixels par seconde — déduite de deux points consécutifs de
    /// la trajectoire, jamais du temps réel écoulé. La montée sonore s'y indexe : sur
    /// le temps réel, elle se désynchroniserait dès que le joueur accélère le vol.
    /// </summary>
    public double Speed
    {
        get
        {
            int i = Math.Min(FlightIndex, this.path.Count - 1);
            return i < 1 ? AimPower : (this.path[i] - this.path[i - 1]).Length / Profile.Dt;
        }
    }

    /// <summary>Distance du satellite à la surface la plus proche, en pixels.</summary>
    public double SurfaceGap
    {
        get
        {
            var at = Satellite;
            double gap = double.MaxValue;
            foreach (var b in Level.Bodies)
                gap = Math.Min(gap, (at - b.PositionAt(0)).Length - b.Radius);
            return gap == double.MaxValue ? double.MaxValue : gap;
        }
    }

    /// <summary>
    /// Proximité au périastre, de 0 (loin) à 1 (au contact). Sert deux fois : à ralentir
    /// le temps, et à faire monter le son. Un frôlement dure quelques dizaines de
    /// millisecondes de simulation — sans ralenti, le moment le plus spectaculaire du
    /// jeu passe entre deux images et le joueur n'apprend jamais ce qu'est une rasante.
    /// </summary>
    public double Periapsis
    {
        get
        {
            double nearest = double.MaxValue, closeness = 0;
            var at = Satellite;

            foreach (var b in Level.Bodies)
            {
                double gap = (at - b.PositionAt(0)).Length - b.Radius;
                if (gap >= nearest)
                    continue;
                nearest = gap;
                closeness = 1 - (gap / (GrazeRadii * b.Radius));
            }

            return InFlight ? Math.Clamp(closeness, 0, 1) : 0;
        }
    }

    /// <summary>Les balises du niveau, cachée en dernier s'il y en a une.</summary>
    public IReadOnlyList<Beacon> AllBeacons { get; } =
        level.Hidden is { } h ? [.. level.Visible, h] : level.Visible;

    // ───────────────────────────── visée ─────────────────────────────

    public void Aim(double angle, double power)
    {
        AimAngle = angle;
        AimPower = Math.Clamp(power, Solver.PowerMin, Solver.PowerMax);
    }

    /// <summary>
    /// Le point de visée qui produit cet angle et cette puissance — l'inverse exact de
    /// <see cref="AimAt"/>. Sert à dessiner un geste : celui qu'on prépare, ou celui
    /// qu'une tentative passée a employé.
    /// </summary>
    public Vec AimPointFor(double angle, double power)
        => Level.Launcher + (new Vec(Math.Cos(angle), Math.Sin(angle)) * (power / Solver.DragToPower));

    /// <summary>Vise depuis un point de l'écran : le glisser donne direction et puissance.</summary>
    public void AimAt(Vec target)
    {
        var d = target - Level.Launcher;
        double len = d.Length;
        if (len < 1e-6)
            return;
        Aim(Math.Atan2(d.Y, d.X), len * Solver.DragToPower);
    }

    /// <summary>La portion de trajectoire montrée avant le tir.</summary>
    public IReadOnlyList<Vec> Preview()
    {
        var full = new List<Vec>();
        this.integrator.Fire(Level, AimAngle, AimPower, full);
        int shown = Math.Min(full.Count, (int)(PreviewSeconds / Profile.Dt));
        return full.GetRange(0, shown);
    }

    // ───────────────────────────── tir ─────────────────────────────

    public void Fire()
    {
        if (InFlight)
            Retry();

        this.path.Clear();
        Array.Fill(this.litAt, -1);
        BeaconsLit = new bool[AllBeacons.Count];

        LastResult = this.integrator.Fire(Level, AimAngle, AimPower, this.path, AllBeacons);
        LastAngle = AimAngle;
        LastPower = AimPower;
        Attempts++;
        InFlight = true;
        FlightIndex = 0;

        RecordWhereBeaconsLight();
        RecordSonar();
        LastStars = Evaluate(LastResult.Value);
        Earned |= LastStars;
    }

    /// <summary>
    /// Avance l'animation. Rend <c>true</c> quand le vol s'achève à cette image.
    /// </summary>
    public bool Advance(int steps = 3)
    {
        if (!InFlight)
            return false;

        FlightIndex += Math.Max(1, steps);
        for (int i = 0; i < BeaconsLit.Length; i++)
        {
            if (this.litAt[i] >= 0 && FlightIndex >= this.litAt[i])
                BeaconsLit[i] = true;
        }

        if (Level.Hidden is not null && BeaconsLit[^1])
            HiddenFound = true;

        if (FlightIndex < this.path.Count)
            return false;

        FlightIndex = this.path.Count;
        InFlight = false;
        Archive();
        return true;
    }

    /// <summary>
    /// Relance immédiate, disponible même en plein vol. Un satellite qui s'échappe met
    /// jusqu'à quarante secondes à sortir de l'aire, et un satellite capturé n'en sort
    /// jamais : imposer cette attente à chaque échec, sur cinquante tentatives par
    /// niveau, transformerait une boucle détendue en boucle pénible.
    /// </summary>
    public void Retry()
    {
        if (InFlight)
            Archive();
        InFlight = false;
        FlightIndex = 0;
        this.path.Clear();
        BeaconsLit = new bool[AllBeacons.Count];
        Array.Fill(this.litAt, -1);
    }

    /// <summary>Efface les fantômes sans toucher aux étoiles déjà gagnées.</summary>
    public void ClearGhosts() => this.ghosts.Clear();

    /// <summary>
    /// Le sonar : chaque tir passé près de la balise cachée laisse une marque au point
    /// d'approche minimale, et les marques PERSISTENT entre les tentatives. C'est ce qui
    /// rend la quatrième étoile trouvable sans la donner — deux marques suffisent à
    /// deviner de quel côté chercher.
    ///
    /// Une fois la balise traversée, plus rien n'est marqué : elle est révélée, le sonar
    /// n'a plus d'objet.
    /// </summary>
    private void RecordSonar()
    {
        if (Level.Hidden is not { } hidden)
            return;

        // Une fois la balise révélée, le sonar n'a plus d'objet : il ne ferait que
        // consteller l'écran de marques pour désigner un point déjà dessiné.
        if (HiddenFound || this.litAt[AllBeacons.Count - 1] >= 0)
            return;

        var best = new Vec(0, 0);
        double nearest = double.MaxValue;

        foreach (var point in this.path)
        {
            double d = (point - hidden.Centre).Length;
            if (d >= nearest)
                continue;
            nearest = d;
            best = point;
        }

        if (nearest > SonarRange)
            return;

        // Une seule marque par zone : cinquante tentatives voisines constelleraient
        // l'écran de points redondants, ce qui masquerait l'information au lieu de
        // la donner.
        for (int i = 0; i < this.pings.Count; i++)
        {
            if ((this.pings[i].At - best).Length > 40)
                continue;
            if (nearest < this.pings[i].Distance)
                this.pings[i] = new Ping(best, nearest);
            return;
        }

        this.pings.Add(new Ping(best, nearest));
    }

    // ───────────────────────────── interne ─────────────────────────────

    /// <summary>
    /// Range la tentative qui vient de finir, et fait de la place en jetant la plus
    /// ancienne — mais <b>jamais un tir gagnant tant qu'il reste un perdant à jeter</b>.
    ///
    /// Le tir gagnant est le fantôme le plus précieux : c'est la référence depuis
    /// laquelle le joueur va chercher les balises manquantes. Le traiter comme les
    /// autres le fait disparaître six essais plus tard, exactement au moment où il sert
    /// le plus. Quand tous les fantômes sont gagnants, on retombe sur le plus ancien —
    /// il n'y a alors plus de raison de préférer l'un à l'autre.
    /// </summary>
    private void Archive()
    {
        if (this.path.Count < 2)
            return;
        this.ghosts.Add(new Ghost([.. this.path], LastResult?.Outcome ?? ShotOutcome.Lost, LastAngle, LastPower));

        if (this.ghosts.Count <= MaxGhosts)
            return;
        int oldestLoss = this.ghosts.FindIndex(g => g.Outcome != ShotOutcome.Won);
        this.ghosts.RemoveAt(oldestLoss < 0 ? 0 : oldestLoss);
    }

    /// <summary>
    /// Une balise traversée doit s'allumer au passage, pas au bilan de fin de tir :
    /// « les deux premières, pas la troisième » se corrige, « 2 sur 3 » ne se corrige pas.
    /// </summary>
    private void RecordWhereBeaconsLight()
    {
        var previous = Level.Launcher;
        for (int k = 0; k < this.path.Count; k++)
        {
            var current = this.path[k];
            for (int b = 0; b < AllBeacons.Count; b++)
            {
                if (this.litAt[b] >= 0)
                    continue;
                if (Geometry.SegmentHitsCircle(previous, current, AllBeacons[b].Centre, AllBeacons[b].Radius))
                    this.litAt[b] = k;
            }
            previous = current;
        }
    }

    private Stars Evaluate(ShotResult r)
    {
        if (!r.Won)
            return Stars.None;

        var stars = Stars.Arrival;
        if (r.Time <= Level.Par * Level.SpeedMargin)
            stars |= Stars.Speed;

        int visible = Level.Visible.Count;
        bool allVisible = visible > 0;
        for (int i = 0; i < visible; i++)
        {
            if (!r.BeaconsHit[i])
            {
                allVisible = false;
                break;
            }
        }

        if (allVisible)
            stars |= Stars.Beacons;

        if (Level.Hidden is not null && r.BeaconsHit.Length > visible && r.BeaconsHit[visible])
            stars |= Stars.Hidden;

        return stars;
    }
}
