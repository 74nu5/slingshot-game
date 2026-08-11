namespace Slingshot.Game;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

using Slingshot.Core;
// Le namespace du projet s'appelle Slingshot.Game, ce qui masque le type Game de XNA.
// L'alias lève l'ambiguïté sans renommer le projet, dont le nom vient du document.
using XnaGame = Microsoft.Xna.Framework.Game;

/// <summary>Les écrans de la boucle complète : menu → sélection → jeu → bilan.</summary>
public enum Screen
{
    Title,
    Levels,
    Play,
    Debrief,
}

public sealed partial class SlingshotGame : XnaGame
{
    /// <summary>
    ///     Toute l'interface est exprimée dans cette toile, projetée ensuite vers la
    ///     résolution réelle par une seule matrice. Décidé au premier jour, précisément
    ///     pour n'avoir jamais à y revenir : les positions en pixels codées en dur sont
    ///     ce qui tue une interface maison, découvertes le jour où quelqu'un lance le jeu
    ///     sur un autre écran que le sien.
    /// 
    ///     Dimensionnée sur la fenêtre par défaut, et pas plus grande : une police bitmap
    ///     ne reste nette qu'à l'échelle entière, or une toile de 1920 réduite dans une
    ///     fenêtre de 1280 impose un facteur 0,667 qui rend le petit texte illisible.
    ///     C'est le travers que le document redoutait pour les SpriteFont étirées — il
    ///     revient par la toile si on la dimensionne au hasard.
    /// </summary>
    private const int CanvasWidth = 1280;

    /// <summary>
    ///     Toute l'interface est exprimée dans cette toile, projetée ensuite vers la
    ///     résolution réelle par une seule matrice. Décidé au premier jour, précisément
    ///     pour n'avoir jamais à y revenir : les positions en pixels codées en dur sont
    ///     ce qui tue une interface maison, découvertes le jour où quelqu'un lance le jeu
    ///     sur un autre écran que le sien.
    /// 
    ///     Dimensionnée sur la fenêtre par défaut, et pas plus grande : une police bitmap
    ///     ne reste nette qu'à l'échelle entière, or une toile de 1920 réduite dans une
    ///     fenêtre de 1280 impose un facteur 0,667 qui rend le petit texte illisible.
    ///     C'est le travers que le document redoutait pour les SpriteFont étirées — il
    ///     revient par la toile si on la dimensionne au hasard.
    /// </summary>
    public const int CanvasHeight = 720;

    // Visée fine : la sensibilité est divisée pendant que Maj est enfoncée. Obligatoire
    // et gratuite — l'étoile des balises n'offre que ~2 px de marge, elle est hors de
    // portée à la souris sans ce mode. Verrouiller de l'accessibilité derrière une
    // progression punirait le joueur qui en a le plus besoin.
    private const float FineFactor = 0.15f;
    private readonly Camera camera = new();
    private readonly GraphicsDeviceManager graphics;
    private readonly Scroll levelScroll = new();
    private readonly string? shotPanel;

    // Mode capture : joue quelques tirs scriptés puis écrit une image et sort. Sert à
    // vérifier le rendu sans intervention humaine, et à illustrer une note ou un
    // rapport de bug sans avoir à décrire ce qu'on voit.
    private readonly string? shotPath;

    private Vec aimPoint;
    private Audio audio = null!;
    private Level[] bank = [];
    private bool chimeArmed = true;
    private Vec dragAimAnchor;
    private bool dragging;

    // L'ancre du glisser en cours : la visée se déplace DEPUIS elle, elle ne saute pas
    // sous le curseur. C'est ce qui permet de repartir du tir précédent.
    private Vector2 dragMouseAnchor;
    private bool fine;
    private PixelFont font = null!;
    private bool fullPreview;
    private KeyboardState keys, lastKeys;
    private double levelClock;
    private int levelIndex;

    private MouseState mouse, lastMouse;

    // ── ce que le bilan a besoin de savoir du tir qui vient de finir ──
    private Stars newStars;
    private Vec panAnchor;
    private Vector2 panMouseAnchor;

    // Déplacement de caméra au bouton droit, ancré comme la visée.
    private bool panning;

    private Progress progress = null!;
    private bool revealHidden;

    private Screen screen = Screen.Title;

    private Session session = null!;
    private ShapeBatch shapes = null!;
    private int shotFrame;
    private bool showQuit;

    private SpriteBatch spriteBatch = null!;
    private Telemetry telemetry = null!;
    private Ui ui = null!;
    private bool wasActive;

    public SlingshotGame(string? screenshotPath = null, string? panel = null) : this()
    {
        this.shotPath = screenshotPath;
        this.shotPanel = panel;
    }

    public SlingshotGame()
    {
        this.graphics = new(this)
        {
            PreferredBackBufferWidth = 1280,
            PreferredBackBufferHeight = 720,
        };

        this.Content.RootDirectory = "Content";
        this.IsMouseVisible = true;
        this.Window.AllowUserResizing = true;
        this.Window.Title = "Slingshot";

        // Pas de temps fixe : la trajectoire prévisualisée et le tir réel doivent
        // suivre exactement le même chemin. C'est la condition du « par » atteignable.
        this.IsFixedTimeStep = true;
        this.TargetElapsedTime = TimeSpan.FromSeconds(1.0 / 60.0);
    }

    protected override void Initialize()
    {
        this.bank = LoadBankOrFallback();
        this.progress = Progress.Load(log: Console.Out);

        // La migration se fait à l'ouverture, contre la banque réellement chargée : elle
        // a besoin des pars pour recalculer les étoiles de vitesse.
        foreach (var note in this.progress.MigrateTo(PhysicsProfile.Current, this.bank))
            Console.WriteLine($"migration : {note}");

        // Un stock de départ, pour que les aides existent avant la boutique.
        if (this.progress.Count(Aid.FullPreview) == 0 && this.progress.Count(Aid.RevealHidden) == 0
                                                      && this.progress.TotalStars == 0)
        {
            this.progress.Grant(Aid.FullPreview, 3);
            this.progress.Grant(Aid.RevealHidden, 3);
        }

        this.telemetry = new(enabled: this.shotPath is null);
        this.LoadLevel(this.progress.FirstUnfinished(this.bank));
        base.Initialize();
    }

    protected override void LoadContent()
    {
        this.spriteBatch = new(this.GraphicsDevice);
        this.shapes = new(this.GraphicsDevice, this.spriteBatch);
        this.font = new(this.GraphicsDevice, this.spriteBatch);
        this.ui = new(this.shapes, this.font);
        this.audio = new() { Volume = this.progress.Settings.Volume };
    }

    protected override void UnloadContent()
    {
        // La sauvegarde à la fermeture est un filet, pas la règle : le bilan écrit déjà
        // dès qu'un niveau est terminé. Perdre une partie parce que le jeu a été fermé
        // d'un Alt+F4 serait un défaut de conception, pas un accident.
        //
        // Le mode capture ne sauvegarde jamais : il joue des tirs scriptés, et ils
        // n'ont rien à faire dans la partie de qui lance une capture d'écran.
        if (this.progress.Dirty && this.shotPath is null)
            this.progress.Save();

        this.telemetry.Dispose();
        this.audio.Dispose();
        this.shapes.Dispose();
        this.font.Dispose();
    }

    protected override void Update(GameTime gameTime)
    {
        this.lastKeys = this.keys;
        this.keys = Keyboard.GetState();
        this.lastMouse = this.mouse;
        this.mouse = Mouse.GetState();

        if (this.bank.Length == 0)
            return;

        this.camera.SetViewport(this.GraphicsDevice.Viewport.Bounds);
        this.ui.Begin(this.mouse, Matrix.Invert(this.CanvasToScreen()));
        this.BuildInterface();

        if (this.shotPath is not null)
        {
            this.ScriptedFrame();
            base.Update(gameTime);
            return;
        }

        this.HandleEscape();
        if (this.screen == Screen.Play)
            this.UpdatePlay(gameTime);

        this.audio.Ambience(this.screen != Screen.Title);
        this.camera.Update(this.session.InFlight && this.progress.Settings.CameraFollow ? this.session.Satellite : null,
            PhysicsProfile.Current.AreaScale);

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        RenderTarget2D? capture = null;

        if (this.shotPath is not null && this.shotFrame > 3)
        {
            var b = this.GraphicsDevice.PresentationParameters.Bounds;
            capture = new(this.GraphicsDevice, b.Width, b.Height);
            this.GraphicsDevice.SetRenderTarget(capture);
        }

        this.GraphicsDevice.Clear(new(4, 6, 12));

        if (this.bank.Length == 0)
        {
            capture?.Dispose();
            base.Draw(gameTime);
            return;
        }

        this.spriteBatch.Begin(blendState: BlendState.NonPremultiplied, samplerState: SamplerState.LinearClamp);

        // L'arène reste visible derrière le menu et le bilan : c'est ce qui rappelle au
        // joueur où il est, et ce qui évite d'avoir à dessiner un fond pour chaque écran.
        this.DrawWorld();

        this.spriteBatch.End();

        // L'interface vit dans sa propre toile : une seule matrice la projette vers la
        // résolution réelle, et le filtrage au plus proche garde la police nette.
        this.spriteBatch.Begin(blendState: BlendState.NonPremultiplied,
            samplerState: SamplerState.PointClamp,
            transformMatrix: this.CanvasToScreen());

        this.ui.End();
        this.spriteBatch.End();

        if (capture is not null)
        {
            this.GraphicsDevice.SetRenderTarget(null);
            this.Capture(capture, this.shotPath!);
            capture.Dispose();
            this.Exit();
        }

        base.Draw(gameTime);
    }

    /// <summary>
    ///     Le jeu LIT la banque, il ne la recalcule pas : une grille plus grossière élirait
    ///     une autre route et donnerait un autre par, ce qui ferait bouger les étoiles déjà
    ///     gagnées. Faute de banque, on cuit un niveau de secours pour rester lançable.
    /// </summary>
    private static Level[] LoadBankOrFallback()
    {
        var profile = PhysicsProfile.Current;
        var path = Path.Combine(AppContext.BaseDirectory, "banque.json");

        if (File.Exists(path))
        {
            var (levels, compat) = LevelBank.Load(path, profile);
            if (compat.Matches && levels.Count > 0)
                return [.. levels];
            Console.WriteLine(compat.Describe());
        }

        var draft = new LevelDraft(
            [new(new(460, 220), 50, 1.0)],
            new(44, 220),
            new(SlingshotBounds.Width - 30, 220, 46));

        var fallback = new Solver(profile).Bake(draft, 3);
        return fallback is null ? [] : [fallback];
    }

    /// <summary>Toile virtuelle → écran, en conservant les proportions et en centrant.</summary>
    private Matrix CanvasToScreen()
    {
        var v = this.GraphicsDevice.Viewport;
        var k = MathF.Min(v.Width / (float)CanvasWidth, v.Height / (float)CanvasHeight);
        return Matrix.CreateScale(k)
               * Matrix.CreateTranslation((v.Width - (CanvasWidth * k)) / 2f,
                   (v.Height - (CanvasHeight * k)) / 2f, 0);
    }

    /// <summary>
    ///     Ouvre un niveau — et ne reconstruit la partie en cours QUE si le niveau change.
    /// 
    ///     Rejouer le même niveau ne doit rien effacer. Les fantômes, les marques de geste et
    ///     les marques de sonar sont tout ce que le joueur a appris ; les jeter parce qu'il
    ///     vient de réussir est exactement le contraire de ce à quoi ils servent. Et le cas
    ///     est la règle, pas l'exception : les quatre étoiles se gagnent sur des
    ///     <b>
    ///         tirs
    ///         différents
    ///     </b>
    ///     , donc atteindre la porte est presque toujours suivi d'une reprise
    ///     du même niveau pour aller chercher les balises. Le joueur y repartait de zéro
    ///     après avoir touché deux balises sur trois — en ayant sous les yeux, une seconde
    ///     plus tôt, la trajectoire qui les touchait.
    /// 
    ///     Conséquence voulue : quitter vers la liste et revenir sur le même niveau conserve
    ///     aussi la séance. Effacer reste possible, mais c'est une décision du joueur — il y
    ///     a un bouton pour ça.
    /// </summary>
    private void LoadLevel(int index)
    {
        if (this.bank.Length == 0)
            return;

        var wanted = ((index % this.bank.Length) + this.bank.Length) % this.bank.Length;
        var changed = this.session is null || wanted != this.levelIndex;

        this.levelIndex = wanted;
        this.newStars = Stars.None;
        this.panning = false;

        if (!changed)
            return;

        this.session = new(this.bank[this.levelIndex], PhysicsProfile.Current);

        // Ce que le joueur a déjà découvert lui reste acquis d'une partie à l'autre.
        if (this.progress.On(this.session.Level).HiddenFound)
            this.session.RestoreHiddenFound();

        this.aimPoint = this.session.Level.Launcher + new Vec(140, 0);
        this.Aim(this.aimPoint);

        // Les aides suivent la séance : elles ont été payées pour ce niveau-ci, et
        // <c>Session.Assisted</c> survit de toute façon à la reprise.
        this.levelClock = 0;
        this.revealHidden = false;
        this.fullPreview = false;
        this.camera.ResetView();
    }

    /// <summary>Échap remonte d'un écran plutôt que de quitter — sauf au menu.</summary>
    private void HandleEscape()
    {
        if (!this.Pressed(Keys.Escape) || this.showQuit)
            return;

        switch (this.screen)
        {
            case Screen.Title: this.showQuit = true; break;
            case Screen.Levels: this.screen = Screen.Title; break;
            case Screen.Debrief: this.screen = Screen.Levels; break;
            case Screen.Play: this.screen = Screen.Levels; break;
        }
    }

    private void UpdatePlay(GameTime gameTime)
    {
        this.levelClock += gameTime.ElapsedGameTime.TotalSeconds;

        this.HandleAiming();
        this.HandleCommands();

        bool[] before = [.. this.session.BeaconsLit];
        var knew = this.session.HiddenFound;
        var finished = this.session.Advance(this.FlightSteps());

        for (var i = 0; i < before.Length; i++)
        {
            if (!before[i] && this.session.BeaconsLit[i])
                this.audio.Chime();
        }

        // La découverte de la cachée mérite son propre son : c'est le seul moment du jeu
        // où le joueur apprend quelque chose qu'il ne pouvait pas déduire.
        if (!knew && this.session.HiddenFound)
        {
            this.audio.Star();
            this.progress.Record(this.session.Level, Stars.None, 0, hiddenFound: true);
            this.progress.Save();
        }

        this.audio.Flight(this.session.InFlight, this.session.Speed, this.session.Periapsis);

        if (finished)
            this.FinishShot();
    }

    /// <summary>
    ///     Le débit de l'animation. Trois régimes, dans cet ordre de priorité :
    /// 
    ///     L'accélération demandée passe avant tout — un satellite capturé en orbite ne sort
    ///     jamais et le joueur doit pouvoir en finir. Sinon, le <b>ralenti au périastre</b> :
    ///     un frôlement dure quelques dizaines de millisecondes simulées, il passerait entre
    ///     deux images. C'est le moment le plus spectaculaire du jeu, et c'est aussi celui
    ///     qui apprend au joueur ce que « rasante » veut dire, sans qu'on le lui explique.
    /// </summary>
    private int FlightSteps()
    {
        if (this.keys.IsKeyDown(Keys.Space))
            return 24;

        var p = this.session.Periapsis;
        return p <= 0 ? 3 : Math.Max(1, (int)Math.Round(3 * (1 - (0.8 * p))));
    }

    /// <summary>
    ///     Un tir vient de s'achever. C'est ici que la mesure part au journal — pour chaque
    ///     tentative, sans exception, y compris les perdantes : le taux d'abandon et le
    ///     nombre d'essais avant la première réussite n'ont aucun sens si l'on ne compte que
    ///     les tirs gagnants.
    /// </summary>
    private void FinishShot()
    {
        if (this.session.LastResult is not { } r)
            return;

        this.telemetry.Record(new(
            this.session.Level.Id, this.session.Level.Difficulty.ToFinish, this.session.Level.Difficulty.ToComplete,
            this.session.AimAngle, this.session.AimPower, r.Outcome, r.Time, this.session.LastStars, this.levelClock));

        if (r.Outcome == ShotOutcome.Crashed)
            this.audio.Impact();
        if (!r.Won)
            return;

        this.audio.Arrival();

        var already = this.progress.On(this.session.Level).Earned;
        var gained = this.session.LastStars;
        if (this.session.Assisted)
            gained &= Stars.Arrival;

        this.newStars = gained & ~already;
        this.progress.Record(this.session.Level, this.session.LastStars, r.Time, this.session.Assisted, this.session.HiddenFound);
        this.progress.Save();

        this.screen = Screen.Debrief;
        this.chimeArmed = true;
    }

    /// <summary>
    ///     Un tir est un GESTE, pas un relâchement de bouton — et c'est toute la différence.
    /// 
    ///     La première version tirait sur n'importe quel relâchement : cliquer un bouton du
    ///     panneau latéral, ou simplement revenir sur la fenêtre après un alt-tab, lançait
    ///     le satellite. C'est le pire des défauts d'entrée, puisqu'il punit le joueur pour
    ///     avoir utilisé l'interface ou changé de fenêtre.
    /// 
    ///     Le geste doit donc COMMENCER dans le monde : fenêtre au premier plan, pointeur
    ///     dans la vue, et pas sur un élément d'interface. Une fois commencé, il se poursuit
    ///     où qu'aille le pointeur — viser hors du cadre est légitime, c'est même ce que
    ///     demande une trajectoire ample. Et il est annulé, jamais converti en tir, si la
    ///     fenêtre perd le premier plan en cours de route.
    /// 
    ///     Le glisser est RELATIF : il déplace la visée au lieu de la téléporter sous le
    ///     curseur. C'est ce qui fait qu'un tir repart du précédent au lieu de tout
    ///     reprendre à zéro — dans un jeu où l'on fait cinquante tentatives par niveau,
    ///     chacune est une correction de la précédente, pas une nouvelle idée. La visée fine
    ///     n'est alors plus un mode à part : c'est le même code avec un facteur plus petit.
    /// </summary>
    private void HandleAiming()
    {
        var pointer = new Vector2(this.mouse.X, this.mouse.Y);
        var shift = this.keys.IsKeyDown(Keys.LeftShift) || this.keys.IsKeyDown(Keys.RightShift);
        var pressed = this.mouse.LeftButton == ButtonState.Pressed;

        bool active = this.IsActive, wasActive = this.wasActive;
        this.wasActive = active;

        if (!active)
        {
            this.dragging = false;
            return;
        }

        // Le clic qui REND le premier plan à la fenêtre ne vise pas : il réveille. Exiger
        // une image d'activité préalable suffit à le distinguer du premier vrai clic.
        var free = wasActive
                   && !this.ui.Blocked && !this.ui.Hovered
                   && this.GraphicsDevice.Viewport.Bounds.Contains(this.mouse.X, this.mouse.Y);

        // Changer de sensibilité en plein geste ne doit pas faire sauter la visée : on
        // réancre sur place. Même raison au démarrage du glisser.
        var reanchor = shift != this.fine;
        this.fine = shift;

        // Le glisser ne DÉMARRE que dans le monde. Le bouton déjà enfoncé en arrivant
        // sur la fenêtre ne compte pas non plus : il appartient au clic précédent.
        if (pressed && !this.dragging && free && this.lastMouse.LeftButton == ButtonState.Released)
        {
            this.dragging = true;
            reanchor = true;
        }

        if (reanchor)
        {
            this.dragMouseAnchor = pointer;
            this.dragAimAnchor = this.aimPoint;
        }

        if (this.dragging && !pressed)
        {
            this.dragging = false;
            this.session.Fire();
            this.audio.Launch();
        }

        if (!this.dragging)
            return;

        var delta = (pointer - this.dragMouseAnchor) * (this.fine ? FineFactor : 1f);
        this.Aim(this.camera.ToWorld(this.camera.ToScreen(this.dragAimAnchor) + delta));
    }

    /// <summary>
    ///     Applique une visée, puis RECONSTRUIT le point de visée depuis l'angle et la
    ///     puissance réellement retenus, bornes comprises. Sans cela, tirer au-delà de la
    ///     puissance maximale allonge le trait à l'écran sans rien changer au tir : le jeu
    ///     montre alors une chose et en fait une autre, ce qui est la définition d'un
    ///     mensonge d'interface.
    /// </summary>
    private void Aim(Vec target)
    {
        this.session.AimAt(target);
        this.aimPoint = this.session.AimPointFor(this.session.AimAngle, this.session.AimPower);
    }

    private void HandleCommands()
    {
        var pointer = new Vector2(this.mouse.X, this.mouse.Y);
        var free = this.IsActive && !this.ui.Blocked && !this.ui.Hovered;

        // La molette zoome — sauf au-dessus de l'interface, où elle appartient au widget
        // qui se trouve dessous : la grille des niveaux défile avec la même molette.
        var notches = (this.mouse.ScrollWheelValue - this.lastMouse.ScrollWheelValue) / 120;
        if (notches != 0 && free)
            this.camera.Wheel(notches, pointer);

        this.HandlePanning(pointer, free);

        // Relance instantanée, disponible même en plein vol.
        if (this.Pressed(Keys.R))
            this.session.Retry();
        if (this.Pressed(Keys.C))
            this.session.ClearGhosts();
        if (this.Pressed(Keys.F))
            this.SetFollow(!this.progress.Settings.CameraFollow);

        if (this.Pressed(Keys.Right) || this.Pressed(Keys.PageDown))
            this.LoadLevel(this.levelIndex + 1);

        if (this.Pressed(Keys.Left) || this.Pressed(Keys.PageUp))
            this.LoadLevel(this.levelIndex - 1);

        // La touche 1 recadre entièrement — zoom ET déplacement. Une vue qu'on a déréglée
        // doit pouvoir revenir d'une touche, sans quoi le déplacement devient un piège.
        if (this.Pressed(Keys.D1))
            this.camera.ResetView();
        if (this.Pressed(Keys.D2))
            this.camera.Zoom = 1.5f;
        if (this.Pressed(Keys.D3))
            this.camera.Zoom = 2f;
        if (this.Pressed(Keys.D4))
            this.camera.Zoom = 3f;
    }

    /// <summary>
    ///     Déplacement de la caméra au bouton droit. Le monde suit exactement le curseur,
    ///     sans lissage : un déplacement qui traîne derrière la main se ressent comme une
    ///     latence, alors que le lissage du zoom, lui, se ressent comme de la douceur.
    /// 
    ///     Le bouton droit plutôt que le gauche parce que le gauche vise déjà, et parce que
    ///     les deux gestes doivent pouvoir se faire sans se déranger.
    /// </summary>
    private void HandlePanning(Vector2 pointer, bool free)
    {
        var held = this.mouse.RightButton == ButtonState.Pressed;

        if (held && !this.panning && free && this.lastMouse.RightButton == ButtonState.Released)
        {
            this.panning = true;
            this.panMouseAnchor = pointer;
            this.panAnchor = this.camera.Pan;
        }

        if (!held || !this.IsActive)
            this.panning = false;
        if (!this.panning)
            return;

        var delta = pointer - this.panMouseAnchor;
        this.camera.Pan = this.panAnchor - (new Vec(delta.X, delta.Y) * (1.0 / this.camera.Scale));
    }

    private void SetGhosts(bool on)
        => this.progress.Settings = this.progress.Settings with { Ghosts = on };

    private void SetFollow(bool on)
        => this.progress.Settings = this.progress.Settings with { CameraFollow = on };

    private bool Pressed(Keys key)
        => this.keys.IsKeyDown(key) && !this.lastKeys.IsKeyDown(key);

    /// <summary>
    ///     Rejoue une petite séance : quelques tirs ratés qui laissent des fantômes, puis
    ///     la route des balises, laissée en fin de vol pour que l'image montre les anneaux
    ///     allumés. Le tout sans souris.
    /// </summary>
    private void ScriptedFrame()
    {
        if (this.shotFrame++ != 0)
            return;

        var level = this.session.Level;
        var solver = new Solver(PhysicsProfile.Current);
        var draft = new LevelDraft(level.Bodies, level.Launcher, level.Target);

        foreach (var (angle, power) in new[] { (-0.55, 300.0), (0.35, 260.0), (-0.15, 400.0) })
        {
            this.session.Aim(angle, power);
            this.session.Fire();

            while (!this.session.Advance(4000))
            {
            }
        }

        var routes = solver.ChooseRoutes(draft, solver.Run(draft), level.Band);

        if (routes is not null)
        {
            this.session.Aim(routes.BeaconRoute.Angle, routes.BeaconRoute.Power);
            this.session.Fire();

            while (!this.session.Advance(4000))
            {
            }
        }

        // La visée reste celle du dernier tir — c'est le comportement réel du jeu, et la
        // capture doit le montrer. Écrire _aimPoint directement désynchroniserait le
        // trait de visée et la prévisualisation, qui ne raconteraient plus la même chose.
        this.aimPoint = this.session.AimPointFor(this.session.AimAngle, this.session.AimPower);

        this.screen = this.shotPanel switch
        {
            "titre" => Screen.Title,
            "liste" => Screen.Levels,
            "bilan" => Screen.Debrief,
            _ => Screen.Play,
        };

        this.showQuit = this.shotPanel == "modale";

        // La capture doit montrer un état COHÉRENT, pas une mise en scène : le bilan lit
        // la progression, on l'alimente donc réellement avec le tir qui vient d'être
        // joué. Rien n'est écrit sur disque — voir UnloadContent.
        if (this.session.LastResult is { Won: true } won)
        {
            this.progress.Record(this.session.Level, this.session.LastStars, won.Time);
            this.newStars = this.session.LastStars;
        }
    }

    /// <summary>
    ///     Écrit la cible de rendu sur disque. Lire le back buffer depuis <c>Update</c> donnait
    ///     une image noire : après l'échange de tampons, il ne contient plus la frame dessinée.
    ///     Passer par une cible explicite retire toute ambiguïté sur ce qu'on capture.
    /// </summary>
    private void Capture(RenderTarget2D target, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        target.SaveAsPng(stream, target.Width, target.Height);

        Console.WriteLine($"Capture écrite : {Path.GetFullPath(path)} ({target.Width}×{target.Height})");
        Console.WriteLine($"  écran {this.screen} · niveau {this.levelIndex + 1}/{this.bank.Length} · " +
                          $"{this.session.Attempts} tentatives · {this.session.Ghosts.Count} fantômes · " +
                          $"étoiles {this.session.Earned}");
    }

    private void DrawWorld()
    {
        var level = this.session.Level;
        var k = this.camera.Scale;

        this.DrawArena();
        if (this.progress.Settings.Ghosts)
            this.DrawGhosts();

        this.DrawBodies(level, k);
        this.DrawGate(level);
        this.DrawSonar();
        this.DrawBeacons();

        // Les deux ensemble, et pas l'un OU l'autre. La première version montrait la
        // trajectoire terminée À LA PLACE de la prévisualisation : le joueur restait
        // coincé sur son tir précédent, visait sans rien voir, et le clic suivant partait
        // donc à l'aveugle. La visée était bien mise à jour — elle n'était simplement
        // pas dessinée, ce qui est le genre de défaut qu'aucun test ne trouve.
        if (this.session.InFlight || this.session.Path.Count > 0)
            this.DrawFlight();

        if (!this.session.InFlight && this.screen == Screen.Play)
            this.DrawPreview();

        this.DrawLauncher(level);
    }

    private void DrawArena()
    {
        // Le cadre plein est l'écran de référence, le pointillé la limite réelle du
        // niveau. L'aire déborde l'écran et c'est le zoom qui la rend lisible : la
        // vraie objection n'était pas que le satellite sorte, mais qu'on le perde de vue.
        var p = PhysicsProfile.Current;
        double mx = SlingshotBounds.HalfWidth(p), my = SlingshotBounds.HalfHeight(p);

        this.shapes.Rect(this.camera.ToScreen(new(-mx, -my)),
            this.camera.ToScreen(new(SlingshotBounds.Width + mx, SlingshotBounds.Height + my)),
            new(139, 154, 181, 60));

        this.shapes.Rect(this.camera.ToScreen(new(0, 0)),
            this.camera.ToScreen(new(SlingshotBounds.Width, SlingshotBounds.Height)),
            new(94, 234, 212, 36));
    }

    /// <summary>
    ///     Les tentatives précédentes, de plus en plus pâles. C'est la fonctionnalité la
    ///     plus rentable du jeu : sans elles le joueur ne peut comparer sa dixième tentative
    ///     à sa troisième, donc il tâtonne au lieu de raisonner. Le coût est nul, les points
    ///     de trajectoire étant déjà là pour l'animation.
    /// </summary>
    private void DrawGhosts()
    {
        var ghosts = this.session.Ghosts;
        var launcher = this.camera.ToScreen(this.session.Level.Launcher);

        for (var g = 0; g < ghosts.Count; g++)
        {
            var alpha = 18 + (42 * (g + 1) / ghosts.Count);
            this.DrawPath(ghosts[g].Path, new(140, 170, 210, alpha), 1.3f);

            // La marque du geste : direction = angle, LONGUEUR = puissance. Elle dit ce
            // que le tracé ne dit pas — avec quelle entrée il a été obtenu. Sans elle,
            // comparer sa dixième tentative à sa troisième reste une comparaison de
            // formes, alors que ce que le joueur corrige est un geste.
            //
            // La pointe est plus lisible que le trait, et c'est voulu : c'est la
            // constellation des pointes qui montre d'un coup d'œil la dispersion des
            // essais, et laquelle a fonctionné.
            var tip = this.camera.ToScreen(this.session.AimPointFor(ghosts[g].Angle, ghosts[g].Power));
            var mark = ghosts[g].Outcome switch
            {
                ShotOutcome.Won => new Color(74, 222, 128),
                ShotOutcome.Crashed => new Color(251, 113, 133),
                _ => new Color(140, 170, 210),
            };

            this.shapes.Line(launcher, tip, new(mark, alpha), 1f);
            this.shapes.Disc(tip, 2.6f, new(mark, Math.Min(220, alpha * 3)));
        }
    }

    private void DrawPath(IReadOnlyList<Vec> path, Color colour, float thickness, int upTo = int.MaxValue)
    {
        var count = Math.Min(path.Count, upTo);
        if (count < 2)
            return;

        var previous = this.camera.ToScreen(path[0]);

        for (var i = 1; i < count; i++)
        {
            var current = this.camera.ToScreen(path[i]);
            this.shapes.Line(previous, current, colour, thickness);
            previous = current;
        }
    }

    private void DrawBodies(Level level, float k)
    {
        foreach (var body in level.Bodies)
        {
            var centre = this.camera.ToScreen(body.Centre);
            var radius = (float)body.Radius * k;

            // Le halo est proportionnel à la masse : il montre la PORTÉE plutôt que la
            // cause, et donne un second canal à la densité, qui n'était lisible que par
            // la couleur — un codage à canal unique qu'un joueur daltonien ne perçoit pas.
            var mass = (float)body.MassFor(PhysicsProfile.Current);
            var reach = radius * (2.2f + MathF.Min(2.2f, mass / 6000f));
            this.shapes.Halo(centre, reach, new(120, 170, 255, 46));

            var hot = MathF.Min(1f, (float)body.Density / 4f);
            this.shapes.Disc(centre, radius, new(
                (int)(120 + (hot * 120)), (int)(150 - (hot * 60)), (int)(230 - (hot * 90))));

            this.shapes.Ring(centre, radius, new(190, 215, 255, 120), 1.4f);

            // L'éclat du frôlement : bref, sur la surface concernée, il apprend au joueur
            // ce que « rasante » veut dire au moment exact où ça se produit.
            if (!this.session.InFlight)
                continue;
            var gap = (this.session.Satellite - body.Centre).Length - body.Radius;

            if (gap < Session.GrazeRadii * body.Radius)
            {
                this.shapes.Ring(centre, radius + 3, new(252, 211, 77,
                    (int)(190 * (1 - (gap / (Session.GrazeRadii * body.Radius))))), 2.4f);
            }
        }
    }

    private void DrawGate(Level level)
    {
        var top = this.camera.ToScreen(new(level.Target.X, level.Target.Y - level.Target.HalfHeight));
        var bottom = this.camera.ToScreen(new(level.Target.X, level.Target.Y + level.Target.HalfHeight));

        this.shapes.Line(top, bottom, new(74, 222, 128), 3.5f);
        var jamb = new Vector2(9 * this.camera.Scale, 0);
        this.shapes.Line(top - jamb, top + jamb, new(74, 222, 128), 2.2f);
        this.shapes.Line(bottom - jamb, bottom + jamb, new(74, 222, 128), 2.2f);
    }

    /// <summary>
    ///     Le sonar. Chaque tir passé près de la balise cachée a laissé une marque à son
    ///     point d'approche minimale, et ces marques persistent entre les tentatives : plus
    ///     la marque est serrée, plus le tir est passé près. Deux marques suffisent à deviner
    ///     de quel côté chercher — le joueur triangule au lieu de ratisser, ce qui est un jeu.
    /// </summary>
    private void DrawSonar()
    {
        foreach (var ping in this.session.Pings)
        {
            var closeness = (float)(1 - (ping.Distance / Session.SonarRange));
            var at = this.camera.ToScreen(ping.At);
            this.shapes.Ring(at, (9 + (26 * (1 - closeness))) * this.camera.Scale,
                new(199, 146, 234, (int)(60 + (120 * closeness))), 1.4f);
        }
    }

    private void DrawBeacons()
    {
        var level = this.session.Level;
        var k = this.camera.Scale;

        for (var i = 0; i < level.Visible.Count; i++)
        {
            var b = level.Visible[i];
            var lit = i < this.session.BeaconsLit.Length && this.session.BeaconsLit[i];
            var colour = lit ? new Color(252, 211, 77) : new Color(252, 211, 77, 140);
            this.shapes.Ring(this.camera.ToScreen(b.Centre), (float)b.Radius * k, colour, lit ? 2.8f : 1.8f);
        }

        // La cachée ne se dessine qu'une fois DÉCOUVERTE — mais elle le reste ensuite,
        // y compris d'une partie à l'autre. Sa difficulté mesurée est la complexité de
        // la route, pas la recherche : la re-cacher n'ajouterait que du travail déjà
        // fait. L'aide RÉVÉLER est l'autre façon de la voir, et elle se paie.
        var hiddenIndex = level.Visible.Count;
        var crossed = hiddenIndex < this.session.BeaconsLit.Length && this.session.BeaconsLit[hiddenIndex];
        var known = this.session.HiddenFound || this.revealHidden;

        if (level.Hidden is { } h && known)
        {
            this.shapes.Ring(this.camera.ToScreen(h.Centre), (float)h.Radius * k,
                new(199, 146, 234, crossed ? 255 : 130), crossed ? 2.8f : 1.8f);
        }
    }

    private void DrawPreview()
    {
        // 1,5 s de vol, sauf si le joueur a dépensé une aide. Tout le jeu tient dans le
        // dosage de cette valeur : à 20 s la trajectoire complète résout le niveau à sa
        // place et il ne reste qu'une recherche par dichotomie — d'où le plafonnement
        // du niveau à une étoile quand l'aide est utilisée.
        var path = this.fullPreview ? this.FullPreview() : this.session.Preview();
        this.DrawPath(path, new(94, 234, 212, this.fullPreview ? 120 : 190), 1.7f);

        // La pointe du geste en cours, dessinée comme celles des fantômes : c'est ce qui
        // rend la comparaison immédiate. « Je suis dix pixels au-dessus du tir qui a
        // marché » se lit, alors que deux courbes qui se ressemblent ne se lisent pas.
        var launcher = this.camera.ToScreen(this.session.Level.Launcher);
        var tip = this.camera.ToScreen(this.aimPoint);
        this.shapes.Line(launcher, tip, new(94, 234, 212, this.fine ? 200 : 90), 1.2f);
        this.shapes.Disc(tip, this.fine ? 4f : 3f, new(94, 234, 212));
    }

    private List<Vec> FullPreview()
    {
        var full = new List<Vec>();
        new Integrator(PhysicsProfile.Current)
            .Fire(this.session.Level, this.session.AimAngle, this.session.AimPower, full);

        return full;
    }

    private void DrawFlight()
    {
        // Le tir achevé s'estompe pour laisser lire la prévisualisation par-dessus, sans
        // disparaître : savoir OÙ le satellite s'est écrasé est ce qui permet de corriger.
        var over = !this.session.InFlight;
        this.DrawPath(this.session.Path, new(56, 189, 248, over ? 110 : 200), over ? 1.5f : 1.9f,
            this.session.FlightIndex);

        if (over && this.session.LastResult is { } r)
        {
            var colour = r.Outcome == ShotOutcome.Won ? new Color(74, 222, 128) : new Color(251, 113, 133);
            this.shapes.Ring(this.camera.ToScreen(this.session.Satellite), 9f, colour);
            return;
        }

        var head = this.camera.ToScreen(this.session.Satellite);
        this.shapes.Disc(head, 4.5f, new(56, 189, 248));
        this.shapes.Halo(head, 16f, new(56, 189, 248, 90));
    }

    private void DrawLauncher(Level level)
    {
        var p = this.camera.ToScreen(level.Launcher);
        var k = this.camera.Scale;
        this.shapes.Line(p + new Vector2(-7 * k, -15 * k), p + new Vector2(-7 * k, 15 * k), new(94, 234, 212), 4f);
        this.shapes.Disc(p, 4.5f, new(94, 234, 212));
    }
}