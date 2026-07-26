namespace Slingshot.Core;

/// <summary>Comment la masse d'un astre se déduit de son rayon et de sa densité.</summary>
public enum MassModel
{
    /// <summary>masse = densité × π r² — cohérent avec une vue 2D.</summary>
    Surface,

    /// <summary>masse = densité × ⁴⁄₃ π r³ — doubler le rayon octuple la masse.</summary>
    Volume
}

/// <summary>
/// Toute constante qui influence une trajectoire vit ici, et nulle part ailleurs.
///
/// En changer une invalide les pars, les bassins et l'emplacement des balises de
/// TOUS les niveaux cuits. Mesuré : resserrer la seule marge de sortie d'écran de
/// 260 à 36 px a fait disparaître un tiers des solutions sur les niveaux témoins.
/// D'où <see cref="Version"/>, à incrémenter à chaque modification de ce fichier.
/// </summary>
public sealed record PhysicsProfile(
    int Version,
    double G,
    double Softening,
    double Dt,
    int MaxSteps,
    double OutOfBoundsMargin,
    double AreaScale,
    MassModel Mass)
{
    public static readonly PhysicsProfile Current = new(
        Version: 1,
        G: 800.0,
        Softening: 20.0,      // ε : évite la singularité en 1/r² lors d'un frôlement
        Dt: 1.0 / 120.0,
        MaxSteps: 2400,       // 20 s de vol — pour que le joueur puisse REGARDER
        OutOfBoundsMargin: 36.0,
        AreaScale: 2.0,       // aire de jeu en multiples de l'écran
        Mass: MassModel.Volume);

    /// <summary>Carré de l'adoucissement, précalculé : il sert à chaque pas.</summary>
    public double Softening2 => Softening * Softening;

    /// <summary>
    /// Plafond réel, mis à l'échelle de l'aire de jeu. <see cref="MaxSteps"/> vaut
    /// pour une aire d'un écran ; une aire deux fois plus vaste demande deux fois
    /// plus de temps pour être traversée, sans quoi les trajectoires amples seraient
    /// coupées avant d'aboutir et le solveur les compterait perdantes.
    /// </summary>
    public int EffectiveMaxSteps => (int)Math.Round(MaxSteps * AreaScale);

    /// <summary>Durée maximale d'un vol, en secondes.</summary>
    public double MaxFlightTime => EffectiveMaxSteps * Dt;
}
