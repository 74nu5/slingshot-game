using Microsoft.Xna.Framework.Audio;

namespace Slingshot.Game;

/// <summary>
/// Les sept sons du jeu, <b>synthétisés en mémoire au démarrage</b>.
///
/// Même raisonnement que pour les formes et la police : pas de pipeline de contenu,
/// donc aucun fichier à cuire et aucune friction MGCB entre Windows, Linux et macOS.
/// Un jeu de gravité n'a besoin ni de voix ni d'instruments — des sinus, du bruit et
/// des enveloppes suffisent, et ils tiennent en deux cents lignes.
///
/// La contrainte de conception, elle, est réelle : la montée continue suit la
/// <b>vitesse simulée</b>, jamais le temps réel. Indexée sur le temps, elle se
/// désynchroniserait dès que le joueur maintient Espace pour accélérer le vol —
/// c'est-à-dire précisément pendant les longues orbites, là où elle sert le plus.
/// </summary>
public sealed class Audio : IDisposable
{
    private const int Rate = 44100;

    private readonly SoundEffect?[] shots = new SoundEffect?[5];
    private readonly SoundEffect? riseSource, bedSource;
    private readonly SoundEffectInstance? rise, bed;

    /// <summary>Faux si le système n'a pas de sortie audio. Le jeu tourne quand même.</summary>
    public bool Available { get; }

    public double Volume { get; set; } = 0.7;

    private enum Cue { Launch, Chime, Impact, Arrival, Star }

    public Audio()
    {
        try
        {
            this.shots[(int)Cue.Launch] = Effect(0.22, (t, d) =>
                Saw(t, Lerp(180, 620, t / d)) * Decay(t, d, 5));

            this.shots[(int)Cue.Chime] = Effect(0.55, (t, d) =>
                ((Sine(t, 880) * 0.6) + (Sine(t, 1320) * 0.3) + (Sine(t, 2640) * 0.1)) * Decay(t, d, 4.5));

            this.shots[(int)Cue.Impact] = Effect(0.42, (t, d) =>
                (Noise(t) * Decay(t, d, 11) * 0.7) + (Sine(t, Lerp(120, 45, t / d)) * Decay(t, d, 6)));

            this.shots[(int)Cue.Arrival] = Effect(0.70, (t, d) =>
            {
                double step = t < 0.11 ? 523.25 : t < 0.22 ? 659.25 : 783.99;
                return ((Sine(t, step) * 0.7) + (Sine(t, step * 2) * 0.2)) * Decay(t, d, 2.6);
            });

            this.shots[(int)Cue.Star] = Effect(0.85, (t, d) =>
                ((Sine(t, 1568) * 0.5) + (Sine(t, 2349) * 0.3) + (Sine(t, 3136) * 0.2)) * Decay(t, d, 3.4));

            // Les deux boucles doivent être continues à la jointure : une seconde
            // exacte sur des fréquences entières l'assure, sans clic au rebouclage.
            this.riseSource = Effect(1.0, (t, _) => (Sine(t, 220) * 0.55) + (Sine(t, 331) * 0.25) + (Sine(t, 110) * 0.2));
            this.bedSource = Effect(2.0, (t, _) =>
                (Sine(t, 55) * 0.5) + (Sine(t, 55.5) * 0.5) + (Sine(t, 82.5) * 0.2));

            this.rise = this.riseSource?.CreateInstance();
            this.bed = this.bedSource?.CreateInstance();

            if (this.rise is not null)
            {
                this.rise.IsLooped = true;
                this.rise.Volume = 0;
                this.rise.Play();
            }
            if (this.bed is not null)
            {
                this.bed.IsLooped = true;
                this.bed.Volume = 0;
                this.bed.Play();
            }

            Available = true;
        }
        catch (NoAudioHardwareException)
        {
            // Machine sans carte son, session distante, intégration continue : on se tait.
            Available = false;
        }
        catch (InvalidOperationException)
        {
            Available = false;
        }
    }

    // ───────────────────────────── déclenchements ─────────────────────────────

    public void Launch() => Play(Cue.Launch, 0.55);
    public void Chime() => Play(Cue.Chime, 0.5);
    public void Impact() => Play(Cue.Impact, 0.55);
    public void Arrival() => Play(Cue.Arrival, 0.6);
    public void Star() => Play(Cue.Star, 0.5);

    /// <summary>
    /// La montée du vol. <paramref name="speed"/> est la vitesse simulée en pixels par
    /// seconde et <paramref name="periapsis"/> la proximité de surface, de 0 à 1 : le
    /// son culmine donc au périastre, qui est aussi l'instant où la vitesse est maximale.
    /// </summary>
    public void Flight(bool inFlight, double speed, double periapsis)
    {
        if (this.rise is null)
            return;

        double intensity = inFlight ? Math.Clamp(speed / 900.0, 0, 1) : 0;
        double target = (intensity * 0.28) + (periapsis * 0.45);

        this.rise.Volume = (float)Math.Clamp(target * Volume, 0, 1);
        this.rise.Pitch = (float)Math.Clamp(-0.35 + (intensity * 0.55) + (periapsis * 0.6), -1, 1);
    }

    public void Ambience(bool on)
    {
        if (this.bed is not null)
            this.bed.Volume = (float)Math.Clamp((on ? 0.16 : 0) * Volume, 0, 1);
    }

    private void Play(Cue cue, double level)
    {
        var effect = this.shots[(int)cue];
        if (effect is null)
            return;

        try
        {
            effect.Play((float)Math.Clamp(level * Volume, 0, 1), 0f, 0f);
        }
        catch (InstancePlayLimitException) { /* la 17ᵉ voix simultanée ne manquera à personne */ }
    }

    public void Dispose()
    {
        this.rise?.Dispose();
        this.bed?.Dispose();
        this.riseSource?.Dispose();
        this.bedSource?.Dispose();
        foreach (var s in this.shots)
            s?.Dispose();
    }

    // ───────────────────────────── synthèse ─────────────────────────────

    /// <summary>Échantillonne une fonction du temps en PCM 16 bits mono.</summary>
    private static SoundEffect? Effect(double seconds, Func<double, double, double> wave)
    {
        int count = (int)(seconds * Rate);
        var pcm = new byte[count * 2];

        for (int i = 0; i < count; i++)
        {
            double v = Math.Clamp(wave(i / (double)Rate, seconds), -1, 1);
            short s = (short)(v * short.MaxValue * 0.85);
            pcm[i * 2] = (byte)s;
            pcm[(i * 2) + 1] = (byte)(s >> 8);
        }

        return new SoundEffect(pcm, Rate, AudioChannels.Mono);
    }

    private static double Sine(double t, double frequency) => Math.Sin(Math.Tau * frequency * t);

    /// <summary>Dent de scie adoucie : plus riche qu'un sinus, moins agressive qu'un carré.</summary>
    private static double Saw(double t, double frequency)
    {
        double phase = t * frequency % 1.0;
        return (((2 * phase) - 1) * 0.6) + (Sine(t, frequency) * 0.4);
    }

    /// <summary>
    /// Bruit blanc à graine fixe. Deux lancements du jeu doivent produire exactement
    /// le même impact — un son qui change à chaque démarrage s'entend.
    /// </summary>
    private static double Noise(double t)
    {
        ulong x = (ulong)(t * Rate) + 0x9E3779B97F4A7C15UL;
        x ^= x >> 30;
        x *= 0xBF58476D1CE4E5B9UL;
        x ^= x >> 27;
        x *= 0x94D049BB133111EBUL;
        x ^= x >> 31;
        return ((x >> 11) / (double)(1UL << 53) * 2) - 1;
    }

    /// <summary>Enveloppe : attaque brève pour éviter le clic, puis décroissance.</summary>
    private static double Decay(double t, double duration, double rate)
    {
        double attack = Math.Min(1, t / 0.004);
        double release = Math.Min(1, (duration - t) / 0.02);
        return attack * release * Math.Exp(-rate * t / duration);
    }

    private static double Lerp(double a, double b, double t) => a + ((b - a) * Math.Clamp(t, 0, 1));
}
