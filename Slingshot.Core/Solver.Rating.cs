namespace Slingshot.Core;

/// <summary>Les formes qu'une route peut prendre. Exclusives entre elles.</summary>
public static class Shapes
{
    public const string Direct = "DIRECTE";
    public const string Sling = "FRONDE";
    public const string DoubleSling = "DOUBLE-FRONDE";
    public const string Backtrack = "ALLER-RETOUR";

    /// <summary>Modificateur, cumulable avec n'importe quelle forme.</summary>
    public const string Grazing = "RASANTE";
}

public sealed partial class Solver
{
    // Seuils calibrés sur la distribution des niveaux témoins. Ils ne valent que
    // pour la résolution de cuisson ci-dessus : la lisibilité en particulier est la
    // plus sensible des trois au maillage.
    private static int NotePrecision(double px) => px >= 9 ? 1 : px >= 7 ? 2 : px >= 5.5 ? 3 : px >= 4.5 ? 4 : 5;
    private static int NoteIntuition(double deg) => deg < 3 ? 1 : deg < 10 ? 2 : deg < 20 ? 3 : deg < 35 ? 4 : 5;
    private static int NoteReadability(double conc) => conc >= 0.7 ? 1 : conc >= 0.55 ? 2 : conc >= 0.42 ? 3 : conc >= 0.3 ? 4 : 5;

    /// <summary>
    /// Complexité d'une route. C'est elle qui note les étoiles balises et cachée :
    /// leur tolérance est quasi constante — ~2 px sur tous les niveaux mesurés —
    /// donc elle ne les distingue pas. Un arc à 123° et une trajectoire à 861° avec
    /// quatre demi-tours ne demandent pas le même effort, à marge égale.
    /// </summary>
    private static int NoteComplexity(WinningShot? s)
    {
        if (s is null)
            return 3;
        var r = s.Value;
        if (r.Deviation < 150 && r.Backtrack < 80)
            return 1;
        if (r.Deviation < 300 && r.Backtrack < 80)
            return 2;
        if (r.Deviation < 500 && r.Winding < 1.5)
            return 3;
        if (r.Deviation < 800 && r.Winding < 2.5)
            return 4;
        return 5;
    }

    /// <summary>
    /// Le caractère du niveau, lu sur la route des BALISES — celle que le concepteur
    /// désigne au joueur.
    ///
    /// L'ancienne règle l'évaluait sur la route cachée, qui est choisie pour maximiser
    /// la bizarrerie : elle était donc sélectionnée pour ses demi-tours, puis étiquetée
    /// « aller-retour ». Raisonnement circulaire, et 53 % des niveaux portaient
    /// l'étiquette contre 7 % en réalité.
    /// </summary>
    public static string Family(WinningShot beaconRoute)
        => beaconRoute.Grazing <= 25
            ? $"{Shape(beaconRoute)}+{Shapes.Grazing}"
            : Shape(beaconRoute);

    /// <summary>La forme seule, sans le modificateur. Exclusive : une route n'en a qu'une.</summary>
    public static string Shape(WinningShot beaconRoute) =>
        beaconRoute.Backtrack >= 80 ? Shapes.Backtrack :
        beaconRoute.Deviation >= 250 ? Shapes.DoubleSling :
        beaconRoute.Deviation >= 100 ? Shapes.Sling :
                                       Shapes.Direct;

    /// <summary>Assemble la fiche à partir du balayage et des routes retenues.</summary>
    public static Rating Rate(Sweep sweep, Routes routes) => new(
        Precision: NotePrecision(sweep.ToleranceInPixels),
        Intuition: NoteIntuition(sweep.IntuitionDegrees),
        Readability: NoteReadability(sweep.Concentration),
        BeaconRoute: NoteComplexity(routes.BeaconRoute),
        HiddenRoute: NoteComplexity(routes.HiddenRoute),
        Family: Family(routes.BeaconRoute));

    // ───────────────────────────── cuisson ─────────────────────────────

    /// <summary>
    /// La cuisson complète d'un niveau. Rend <c>null</c> si le niveau ne mérite pas
    /// d'exister : insolvable, gagné par le tir direct, sans second bassin trouvable,
    /// ou sans place pour trois balises.
    ///
    /// Le tri ne porte PAS sur la solvabilité — mesuré, zéro insolvable sur 30 tirages.
    /// Ce qui manque à un niveau tiré au hasard, ce n'est pas une solution : c'est une
    /// raison d'exister.
    /// </summary>
    public Level? Bake(LevelDraft draft, int band)
    {
        var sweep = Run(draft);
        if (!sweep.Solvable)
            return null;
        if (DirectShotWins(draft))
            return null;

        var routes = ChooseRoutes(draft, sweep, band);
        if (routes is null)
            return null;

        return new Level(
            PhysicsVersion: this.p.Version,
            Band: band,
            Bodies: draft.Bodies,
            Launcher: draft.Launcher,
            Target: draft.Target,
            Visible: routes.Visible,
            Hidden: routes.Hidden,
            Par: sweep.Par,
            Difficulty: Rate(sweep, routes));
    }

    /// <summary>
    /// Le filtre le plus important du générateur : si viser la porte suffit, le niveau
    /// n'utilise pas la gravité et n'a aucun intérêt.
    /// </summary>
    public bool DirectShotWins(LevelDraft draft)
    {
        double angle = Math.Atan2(
            draft.Target.Y - draft.Launcher.Y,
            draft.Target.X - draft.Launcher.X);

        for (int k = 0; k < 20; k++)
        {
            double power = PowerMin + (k * (PowerMax - PowerMin) / 19.0);
            if (this.integrator.Fire(draft.Bodies, draft.Launcher, draft.Target, angle, power).Won)
                return true;
        }
        return false;
    }
}
