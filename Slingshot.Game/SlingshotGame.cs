using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Slingshot.Core;

// Le namespace du projet s'appelle Slingshot.Game, ce qui masque le type Game de XNA.
// L'alias lève l'ambiguïté sans renommer le projet, dont le nom vient du document.
using XnaGame = Microsoft.Xna.Framework.Game;

namespace Slingshot.Game;

/// <summary>Les écrans de la boucle complète : menu → sélection → jeu → bilan.</summary>
public enum Screen { Title, Levels, Play, Debrief }

public sealed partial class SlingshotGame : XnaGame
{
    private readonly GraphicsDeviceManager _graphics;
    private readonly Camera _camera = new();

    /// <summary>
    /// Toute l'interface est exprimée dans cette toile, projetée ensuite vers la
    /// résolution réelle par une seule matrice. Décidé au premier jour, précisément
    /// pour n'avoir jamais à y revenir : les positions en pixels codées en dur sont
    /// ce qui tue une interface maison, découvertes le jour où quelqu'un lance le jeu
    /// sur un autre écran que le sien.
    ///
    /// Dimensionnée sur la fenêtre par défaut, et pas plus grande : une police bitmap
    /// ne reste nette qu'à l'échelle entière, or une toile de 1920 réduite dans une
    /// fenêtre de 1280 impose un facteur 0,667 qui rend le petit texte illisible.
    /// C'est le travers que le document redoutait pour les SpriteFont étirées — il
    /// revient par la toile si on la dimensionne au hasard.
    /// </summary>
    public const int CanvasWidth = 1280, CanvasHeight = 720;

    private SpriteBatch _spriteBatch = null!;
    private ShapeBatch _shapes = null!;
    private PixelFont _font = null!;
    private Ui _ui = null!;
    private Audio _audio = null!;

    private Session _session = null!;
    private Level[] _bank = [];
    private int _levelIndex;

    private Progress _progress = null!;
    private Telemetry _telemetry = null!;

    private Screen _screen = Screen.Title;
    private readonly Scroll _levelScroll = new();
    private bool _showQuit;

    // ── ce que le bilan a besoin de savoir du tir qui vient de finir ──
    private Stars _newStars;
    private double _levelClock;
    private bool _chimeArmed = true;

    private MouseState _mouse, _lastMouse;
    private KeyboardState _keys, _lastKeys;

    // Visée fine : la sensibilité est divisée pendant que Maj est enfoncée. Obligatoire
    // et gratuite — l'étoile des balises n'offre que ~2 px de marge, elle est hors de
    // portée à la souris sans ce mode. Verrouiller de l'accessibilité derrière une
    // progression punirait le joueur qui en a le plus besoin.
    private const float FineFactor = 0.15f;
    private bool _fine;

    // L'ancre du glisser en cours : la visée se déplace DEPUIS elle, elle ne saute pas
    // sous le curseur. C'est ce qui permet de repartir du tir précédent.
    private Vector2 _dragMouseAnchor;
    private Vec _dragAimAnchor;

    private Vec _aimPoint;
    private bool _dragging;
    private bool _wasActive;

    // Déplacement de caméra au bouton droit, ancré comme la visée.
    private bool _panning;
    private Vector2 _panMouseAnchor;
    private Vec _panAnchor;
    private bool _revealHidden;
    private bool _fullPreview;

    // Mode capture : joue quelques tirs scriptés puis écrit une image et sort. Sert à
    // vérifier le rendu sans intervention humaine, et à illustrer une note ou un
    // rapport de bug sans avoir à décrire ce qu'on voit.
    private readonly string? _shotPath;
    private readonly string? _shotPanel;
    private int _shotFrame;

    public SlingshotGame(string? screenshotPath = null, string? panel = null) : this()
    {
        _shotPath = screenshotPath;
        _shotPanel = panel;
    }

    public SlingshotGame()
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1280,
            PreferredBackBufferHeight = 720
        };
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        Window.Title = "Slingshot";

        // Pas de temps fixe : la trajectoire prévisualisée et le tir réel doivent
        // suivre exactement le même chemin. C'est la condition du « par » atteignable.
        IsFixedTimeStep = true;
        TargetElapsedTime = TimeSpan.FromSeconds(1.0 / 60.0);
    }

    protected override void Initialize()
    {
        _bank = LoadBankOrFallback();
        _progress = Progress.Load(log: Console.Out);

        // La migration se fait à l'ouverture, contre la banque réellement chargée : elle
        // a besoin des pars pour recalculer les étoiles de vitesse.
        foreach (var note in _progress.MigrateTo(PhysicsProfile.Current, _bank))
            Console.WriteLine($"migration : {note}");

        // Un stock de départ, pour que les aides existent avant la boutique.
        if (_progress.Count(Aid.FullPreview) == 0 && _progress.Count(Aid.RevealHidden) == 0
            && _progress.TotalStars == 0)
        {
            _progress.Grant(Aid.FullPreview, 3);
            _progress.Grant(Aid.RevealHidden, 3);
        }

        _telemetry = new Telemetry(enabled: _shotPath is null);
        LoadLevel(_progress.FirstUnfinished(_bank));
        base.Initialize();
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);
        _shapes = new ShapeBatch(GraphicsDevice, _spriteBatch);
        _font = new PixelFont(GraphicsDevice, _spriteBatch);
        _ui = new Ui(_shapes, _font);
        _audio = new Audio { Volume = _progress.Settings.Volume };
    }

    protected override void UnloadContent()
    {
        // La sauvegarde à la fermeture est un filet, pas la règle : le bilan écrit déjà
        // dès qu'un niveau est terminé. Perdre une partie parce que le jeu a été fermé
        // d'un Alt+F4 serait un défaut de conception, pas un accident.
        //
        // Le mode capture ne sauvegarde jamais : il joue des tirs scriptés, et ils
        // n'ont rien à faire dans la partie de qui lance une capture d'écran.
        if (_progress.Dirty && _shotPath is null) _progress.Save();

        _telemetry.Dispose();
        _audio.Dispose();
        _shapes.Dispose();
        _font.Dispose();
    }

    /// <summary>Toile virtuelle → écran, en conservant les proportions et en centrant.</summary>
    private Matrix CanvasToScreen()
    {
        var v = GraphicsDevice.Viewport;
        float k = MathF.Min(v.Width / (float)CanvasWidth, v.Height / (float)CanvasHeight);
        return Matrix.CreateScale(k)
             * Matrix.CreateTranslation((v.Width - CanvasWidth * k) / 2f,
                                        (v.Height - CanvasHeight * k) / 2f, 0);
    }

    /// <summary>
    /// Le jeu LIT la banque, il ne la recalcule pas : une grille plus grossière élirait
    /// une autre route et donnerait un autre par, ce qui ferait bouger les étoiles déjà
    /// gagnées. Faute de banque, on cuit un niveau de secours pour rester lançable.
    /// </summary>
    private static Level[] LoadBankOrFallback()
    {
        var profile = PhysicsProfile.Current;
        var path = Path.Combine(AppContext.BaseDirectory, "banque.json");

        if (File.Exists(path))
        {
            var (levels, compat) = LevelBank.Load(path, profile);
            if (compat.Matches && levels.Count > 0) return [.. levels];
            Console.WriteLine(compat.Describe());
        }

        var draft = new LevelDraft(
            [new Body(new Vec(460, 220), 50, 1.0)],
            new Vec(44, 220),
            new Gate(SlingshotBounds.Width - 30, 220, 46));

        var fallback = new Solver(profile).Bake(draft, band: 3);
        return fallback is null ? [] : [fallback];
    }

    /// <summary>
    /// Ouvre un niveau — et ne reconstruit la partie en cours QUE si le niveau change.
    ///
    /// Rejouer le même niveau ne doit rien effacer. Les fantômes, les marques de geste et
    /// les marques de sonar sont tout ce que le joueur a appris ; les jeter parce qu'il
    /// vient de réussir est exactement le contraire de ce à quoi ils servent. Et le cas
    /// est la règle, pas l'exception : les quatre étoiles se gagnent sur des <b>tirs
    /// différents</b>, donc atteindre la porte est presque toujours suivi d'une reprise
    /// du même niveau pour aller chercher les balises. Le joueur y repartait de zéro
    /// après avoir touché deux balises sur trois — en ayant sous les yeux, une seconde
    /// plus tôt, la trajectoire qui les touchait.
    ///
    /// Conséquence voulue : quitter vers la liste et revenir sur le même niveau conserve
    /// aussi la séance. Effacer reste possible, mais c'est une décision du joueur — il y
    /// a un bouton pour ça.
    /// </summary>
    private void LoadLevel(int index)
    {
        if (_bank.Length == 0) return;

        int wanted = ((index % _bank.Length) + _bank.Length) % _bank.Length;
        bool changed = _session is null || wanted != _levelIndex;

        _levelIndex = wanted;
        _newStars = Stars.None;
        _panning = false;

        if (!changed) return;

        _session = new Session(_bank[_levelIndex], PhysicsProfile.Current);

        // Ce que le joueur a déjà découvert lui reste acquis d'une partie à l'autre.
        if (_progress.On(_session.Level).HiddenFound) _session.RestoreHiddenFound();

        _aimPoint = _session.Level.Launcher + new Vec(140, 0);
        Aim(_aimPoint);

        // Les aides suivent la séance : elles ont été payées pour ce niveau-ci, et
        // <c>Session.Assisted</c> survit de toute façon à la reprise.
        _levelClock = 0;
        _revealHidden = false;
        _fullPreview = false;
        _camera.ResetView();
    }

    protected override void Update(GameTime gameTime)
    {
        _lastKeys = _keys; _keys = Keyboard.GetState();
        _lastMouse = _mouse; _mouse = Mouse.GetState();

        if (_bank.Length == 0) return;

        _camera.SetViewport(GraphicsDevice.Viewport.Bounds);
        _ui.Begin(_mouse, Matrix.Invert(CanvasToScreen()));
        BuildInterface();

        if (_shotPath is not null) { ScriptedFrame(); base.Update(gameTime); return; }

        HandleEscape();
        if (_screen == Screen.Play) UpdatePlay(gameTime);

        _audio.Ambience(_screen != Screen.Title);
        _camera.Update(_session.InFlight && _progress.Settings.CameraFollow ? _session.Satellite : null,
                       PhysicsProfile.Current.AreaScale);
        base.Update(gameTime);
    }

    /// <summary>Échap remonte d'un écran plutôt que de quitter — sauf au menu.</summary>
    private void HandleEscape()
    {
        if (!Pressed(Keys.Escape) || _showQuit) return;

        switch (_screen)
        {
            case Screen.Title: _showQuit = true; break;
            case Screen.Levels: _screen = Screen.Title; break;
            case Screen.Debrief: _screen = Screen.Levels; break;
            case Screen.Play: _screen = Screen.Levels; break;
        }
    }

    private void UpdatePlay(GameTime gameTime)
    {
        _levelClock += gameTime.ElapsedGameTime.TotalSeconds;

        HandleAiming();
        HandleCommands();

        bool[] before = [.. _session.BeaconsLit];
        bool knew = _session.HiddenFound;
        bool finished = _session.Advance(FlightSteps());

        for (int i = 0; i < before.Length; i++)
            if (!before[i] && _session.BeaconsLit[i]) _audio.Chime();

        // La découverte de la cachée mérite son propre son : c'est le seul moment du jeu
        // où le joueur apprend quelque chose qu'il ne pouvait pas déduire.
        if (!knew && _session.HiddenFound)
        {
            _audio.Star();
            _progress.Record(_session.Level, Stars.None, 0, hiddenFound: true);
            _progress.Save();
        }

        _audio.Flight(_session.InFlight, _session.Speed, _session.Periapsis);

        if (finished) FinishShot();
    }

    /// <summary>
    /// Le débit de l'animation. Trois régimes, dans cet ordre de priorité :
    ///
    /// L'accélération demandée passe avant tout — un satellite capturé en orbite ne sort
    /// jamais et le joueur doit pouvoir en finir. Sinon, le <b>ralenti au périastre</b> :
    /// un frôlement dure quelques dizaines de millisecondes simulées, il passerait entre
    /// deux images. C'est le moment le plus spectaculaire du jeu, et c'est aussi celui
    /// qui apprend au joueur ce que « rasante » veut dire, sans qu'on le lui explique.
    /// </summary>
    private int FlightSteps()
    {
        if (_keys.IsKeyDown(Keys.Space)) return 24;

        double p = _session.Periapsis;
        return p <= 0 ? 3 : Math.Max(1, (int)Math.Round(3 * (1 - 0.8 * p)));
    }

    /// <summary>
    /// Un tir vient de s'achever. C'est ici que la mesure part au journal — pour chaque
    /// tentative, sans exception, y compris les perdantes : le taux d'abandon et le
    /// nombre d'essais avant la première réussite n'ont aucun sens si l'on ne compte que
    /// les tirs gagnants.
    /// </summary>
    private void FinishShot()
    {
        if (_session.LastResult is not { } r) return;

        _telemetry.Record(new Attempt(
            _session.Level.Id, _session.Level.Difficulty.ToFinish, _session.Level.Difficulty.ToComplete,
            _session.AimAngle, _session.AimPower, r.Outcome, r.Time, _session.LastStars, _levelClock));

        if (r.Outcome == ShotOutcome.Crashed) _audio.Impact();
        if (!r.Won) return;

        _audio.Arrival();

        var already = _progress.On(_session.Level).Earned;
        var gained = _session.LastStars;
        if (_session.Assisted) gained &= Stars.Arrival;

        _newStars = gained & ~already;
        _progress.Record(_session.Level, _session.LastStars, r.Time, _session.Assisted, _session.HiddenFound);
        _progress.Save();

        _screen = Screen.Debrief;
        _chimeArmed = true;
    }

    /// <summary>
    /// Un tir est un GESTE, pas un relâchement de bouton — et c'est toute la différence.
    ///
    /// La première version tirait sur n'importe quel relâchement : cliquer un bouton du
    /// panneau latéral, ou simplement revenir sur la fenêtre après un alt-tab, lançait
    /// le satellite. C'est le pire des défauts d'entrée, puisqu'il punit le joueur pour
    /// avoir utilisé l'interface ou changé de fenêtre.
    ///
    /// Le geste doit donc COMMENCER dans le monde : fenêtre au premier plan, pointeur
    /// dans la vue, et pas sur un élément d'interface. Une fois commencé, il se poursuit
    /// où qu'aille le pointeur — viser hors du cadre est légitime, c'est même ce que
    /// demande une trajectoire ample. Et il est annulé, jamais converti en tir, si la
    /// fenêtre perd le premier plan en cours de route.
    ///
    /// Le glisser est RELATIF : il déplace la visée au lieu de la téléporter sous le
    /// curseur. C'est ce qui fait qu'un tir repart du précédent au lieu de tout
    /// reprendre à zéro — dans un jeu où l'on fait cinquante tentatives par niveau,
    /// chacune est une correction de la précédente, pas une nouvelle idée. La visée fine
    /// n'est alors plus un mode à part : c'est le même code avec un facteur plus petit.
    /// </summary>
    private void HandleAiming()
    {
        var pointer = new Vector2(_mouse.X, _mouse.Y);
        bool shift = _keys.IsKeyDown(Keys.LeftShift) || _keys.IsKeyDown(Keys.RightShift);
        bool pressed = _mouse.LeftButton == ButtonState.Pressed;

        bool active = IsActive, wasActive = _wasActive;
        _wasActive = active;

        if (!active)
        {
            _dragging = false;
            return;
        }

        // Le clic qui REND le premier plan à la fenêtre ne vise pas : il réveille. Exiger
        // une image d'activité préalable suffit à le distinguer du premier vrai clic.
        bool free = wasActive
                 && !_ui.Blocked && !_ui.Hovered
                 && GraphicsDevice.Viewport.Bounds.Contains(_mouse.X, _mouse.Y);

        // Changer de sensibilité en plein geste ne doit pas faire sauter la visée : on
        // réancre sur place. Même raison au démarrage du glisser.
        bool reanchor = shift != _fine;
        _fine = shift;

        // Le glisser ne DÉMARRE que dans le monde. Le bouton déjà enfoncé en arrivant
        // sur la fenêtre ne compte pas non plus : il appartient au clic précédent.
        if (pressed && !_dragging && free && _lastMouse.LeftButton == ButtonState.Released)
        {
            _dragging = true;
            reanchor = true;
        }

        if (reanchor)
        {
            _dragMouseAnchor = pointer;
            _dragAimAnchor = _aimPoint;
        }

        if (_dragging && !pressed)
        {
            _dragging = false;
            _session.Fire();
            _audio.Launch();
        }

        if (!_dragging) return;

        var delta = (pointer - _dragMouseAnchor) * (_fine ? FineFactor : 1f);
        Aim(_camera.ToWorld(_camera.ToScreen(_dragAimAnchor) + delta));
    }

    /// <summary>
    /// Applique une visée, puis RECONSTRUIT le point de visée depuis l'angle et la
    /// puissance réellement retenus, bornes comprises. Sans cela, tirer au-delà de la
    /// puissance maximale allonge le trait à l'écran sans rien changer au tir : le jeu
    /// montre alors une chose et en fait une autre, ce qui est la définition d'un
    /// mensonge d'interface.
    /// </summary>
    private void Aim(Vec target)
    {
        _session.AimAt(target);
        _aimPoint = _session.AimPointFor(_session.AimAngle, _session.AimPower);
    }

    private void HandleCommands()
    {
        var pointer = new Vector2(_mouse.X, _mouse.Y);
        bool free = IsActive && !_ui.Blocked && !_ui.Hovered;

        // La molette zoome — sauf au-dessus de l'interface, où elle appartient au widget
        // qui se trouve dessous : la grille des niveaux défile avec la même molette.
        int notches = (_mouse.ScrollWheelValue - _lastMouse.ScrollWheelValue) / 120;
        if (notches != 0 && free) _camera.Wheel(notches, pointer);

        HandlePanning(pointer, free);

        // Relance instantanée, disponible même en plein vol.
        if (Pressed(Keys.R)) _session.Retry();
        if (Pressed(Keys.C)) _session.ClearGhosts();
        if (Pressed(Keys.F)) SetFollow(!_progress.Settings.CameraFollow);

        if (Pressed(Keys.Right) || Pressed(Keys.PageDown)) LoadLevel(_levelIndex + 1);
        if (Pressed(Keys.Left) || Pressed(Keys.PageUp)) LoadLevel(_levelIndex - 1);

        // La touche 1 recadre entièrement — zoom ET déplacement. Une vue qu'on a déréglée
        // doit pouvoir revenir d'une touche, sans quoi le déplacement devient un piège.
        if (Pressed(Keys.D1)) _camera.ResetView();
        if (Pressed(Keys.D2)) _camera.Zoom = 1.5f;
        if (Pressed(Keys.D3)) _camera.Zoom = 2f;
        if (Pressed(Keys.D4)) _camera.Zoom = 3f;
    }

    /// <summary>
    /// Déplacement de la caméra au bouton droit. Le monde suit exactement le curseur,
    /// sans lissage : un déplacement qui traîne derrière la main se ressent comme une
    /// latence, alors que le lissage du zoom, lui, se ressent comme de la douceur.
    ///
    /// Le bouton droit plutôt que le gauche parce que le gauche vise déjà, et parce que
    /// les deux gestes doivent pouvoir se faire sans se déranger.
    /// </summary>
    private void HandlePanning(Vector2 pointer, bool free)
    {
        bool held = _mouse.RightButton == ButtonState.Pressed;

        if (held && !_panning && free && _lastMouse.RightButton == ButtonState.Released)
        {
            _panning = true;
            _panMouseAnchor = pointer;
            _panAnchor = _camera.Pan;
        }

        if (!held || !IsActive) _panning = false;
        if (!_panning) return;

        var delta = pointer - _panMouseAnchor;
        _camera.Pan = _panAnchor - new Vec(delta.X, delta.Y) * (1.0 / _camera.Scale);
    }

    private void SetGhosts(bool on) => _progress.Settings = _progress.Settings with { Ghosts = on };
    private void SetFollow(bool on) => _progress.Settings = _progress.Settings with { CameraFollow = on };

    private bool Pressed(Keys key) => _keys.IsKeyDown(key) && !_lastKeys.IsKeyDown(key);

    /// <summary>
    /// Rejoue une petite séance : quelques tirs ratés qui laissent des fantômes, puis
    /// la route des balises, laissée en fin de vol pour que l'image montre les anneaux
    /// allumés. Le tout sans souris.
    /// </summary>
    private void ScriptedFrame()
    {
        if (_shotFrame++ != 0) return;

        var level = _session.Level;
        var solver = new Solver(PhysicsProfile.Current);
        var draft = new LevelDraft(level.Bodies, level.Launcher, level.Target);

        foreach (var (angle, power) in new[] { (-0.55, 300.0), (0.35, 260.0), (-0.15, 400.0) })
        {
            _session.Aim(angle, power);
            _session.Fire();
            while (!_session.Advance(4000)) { }
        }

        var routes = solver.ChooseRoutes(draft, solver.Run(draft), level.Band);
        if (routes is not null)
        {
            _session.Aim(routes.BeaconRoute.Angle, routes.BeaconRoute.Power);
            _session.Fire();
            while (!_session.Advance(4000)) { }
        }

        // La visée reste celle du dernier tir — c'est le comportement réel du jeu, et la
        // capture doit le montrer. Écrire _aimPoint directement désynchroniserait le
        // trait de visée et la prévisualisation, qui ne raconteraient plus la même chose.
        _aimPoint = _session.AimPointFor(_session.AimAngle, _session.AimPower);

        _screen = _shotPanel switch
        {
            "titre" => Screen.Title,
            "liste" => Screen.Levels,
            "bilan" => Screen.Debrief,
            _ => Screen.Play
        };
        _showQuit = _shotPanel == "modale";

        // La capture doit montrer un état COHÉRENT, pas une mise en scène : le bilan lit
        // la progression, on l'alimente donc réellement avec le tir qui vient d'être
        // joué. Rien n'est écrit sur disque — voir UnloadContent.
        if (_session.LastResult is { Won: true } won)
        {
            _progress.Record(_session.Level, _session.LastStars, won.Time);
            _newStars = _session.LastStars;
        }
    }

    /// <summary>
    /// Écrit la cible de rendu sur disque. Lire le back buffer depuis <c>Update</c> donnait
    /// une image noire : après l'échange de tampons, il ne contient plus la frame dessinée.
    /// Passer par une cible explicite retire toute ambiguïté sur ce qu'on capture.
    /// </summary>
    private void Capture(RenderTarget2D target, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        target.SaveAsPng(stream, target.Width, target.Height);

        Console.WriteLine($"Capture écrite : {Path.GetFullPath(path)} ({target.Width}×{target.Height})");
        Console.WriteLine($"  écran {_screen} · niveau {_levelIndex + 1}/{_bank.Length} · " +
                          $"{_session.Attempts} tentatives · {_session.Ghosts.Count} fantômes · " +
                          $"étoiles {_session.Earned}");
    }

    protected override void Draw(GameTime gameTime)
    {
        RenderTarget2D? capture = null;
        if (_shotPath is not null && _shotFrame > 3)
        {
            var b = GraphicsDevice.PresentationParameters.Bounds;
            capture = new RenderTarget2D(GraphicsDevice, b.Width, b.Height);
            GraphicsDevice.SetRenderTarget(capture);
        }

        GraphicsDevice.Clear(new Color(4, 6, 12));
        if (_bank.Length == 0) { capture?.Dispose(); base.Draw(gameTime); return; }

        _spriteBatch.Begin(blendState: BlendState.NonPremultiplied, samplerState: SamplerState.LinearClamp);

        // L'arène reste visible derrière le menu et le bilan : c'est ce qui rappelle au
        // joueur où il est, et ce qui évite d'avoir à dessiner un fond pour chaque écran.
        DrawWorld();

        _spriteBatch.End();

        // L'interface vit dans sa propre toile : une seule matrice la projette vers la
        // résolution réelle, et le filtrage au plus proche garde la police nette.
        _spriteBatch.Begin(blendState: BlendState.NonPremultiplied,
                           samplerState: SamplerState.PointClamp,
                           transformMatrix: CanvasToScreen());
        _ui.End();
        _spriteBatch.End();

        if (capture is not null)
        {
            GraphicsDevice.SetRenderTarget(null);
            Capture(capture, _shotPath!);
            capture.Dispose();
            Exit();
        }

        base.Draw(gameTime);
    }

    private void DrawWorld()
    {
        var level = _session.Level;
        float k = _camera.Scale;

        DrawArena();
        if (_progress.Settings.Ghosts) DrawGhosts();
        DrawBodies(level, k);
        DrawGate(level);
        DrawSonar();
        DrawBeacons();

        // Les deux ensemble, et pas l'un OU l'autre. La première version montrait la
        // trajectoire terminée À LA PLACE de la prévisualisation : le joueur restait
        // coincé sur son tir précédent, visait sans rien voir, et le clic suivant partait
        // donc à l'aveugle. La visée était bien mise à jour — elle n'était simplement
        // pas dessinée, ce qui est le genre de défaut qu'aucun test ne trouve.
        if (_session.InFlight || _session.Path.Count > 0) DrawFlight();
        if (!_session.InFlight && _screen == Screen.Play) DrawPreview();

        DrawLauncher(level);
    }

    private void DrawArena()
    {
        // Le cadre plein est l'écran de référence, le pointillé la limite réelle du
        // niveau. L'aire déborde l'écran et c'est le zoom qui la rend lisible : la
        // vraie objection n'était pas que le satellite sorte, mais qu'on le perde de vue.
        var p = PhysicsProfile.Current;
        double mx = SlingshotBounds.HalfWidth(p), my = SlingshotBounds.HalfHeight(p);

        _shapes.Rect(_camera.ToScreen(new Vec(-mx, -my)),
                     _camera.ToScreen(new Vec(SlingshotBounds.Width + mx, SlingshotBounds.Height + my)),
                     new Color(139, 154, 181, 60), 1.5f);
        _shapes.Rect(_camera.ToScreen(new Vec(0, 0)),
                     _camera.ToScreen(new Vec(SlingshotBounds.Width, SlingshotBounds.Height)),
                     new Color(94, 234, 212, 36), 1.5f);
    }

    /// <summary>
    /// Les tentatives précédentes, de plus en plus pâles. C'est la fonctionnalité la
    /// plus rentable du jeu : sans elles le joueur ne peut comparer sa dixième tentative
    /// à sa troisième, donc il tâtonne au lieu de raisonner. Le coût est nul, les points
    /// de trajectoire étant déjà là pour l'animation.
    /// </summary>
    private void DrawGhosts()
    {
        var ghosts = _session.Ghosts;
        var launcher = _camera.ToScreen(_session.Level.Launcher);

        for (int g = 0; g < ghosts.Count; g++)
        {
            int alpha = 18 + 42 * (g + 1) / ghosts.Count;
            DrawPath(ghosts[g].Path, new Color(140, 170, 210, alpha), 1.3f);

            // La marque du geste : direction = angle, LONGUEUR = puissance. Elle dit ce
            // que le tracé ne dit pas — avec quelle entrée il a été obtenu. Sans elle,
            // comparer sa dixième tentative à sa troisième reste une comparaison de
            // formes, alors que ce que le joueur corrige est un geste.
            //
            // La pointe est plus lisible que le trait, et c'est voulu : c'est la
            // constellation des pointes qui montre d'un coup d'œil la dispersion des
            // essais, et laquelle a fonctionné.
            var tip = _camera.ToScreen(_session.AimPointFor(ghosts[g].Angle, ghosts[g].Power));
            var mark = ghosts[g].Outcome switch
            {
                ShotOutcome.Won => new Color(74, 222, 128),
                ShotOutcome.Crashed => new Color(251, 113, 133),
                _ => new Color(140, 170, 210)
            };

            _shapes.Line(launcher, tip, new Color(mark, alpha), 1f);
            _shapes.Disc(tip, 2.6f, new Color(mark, Math.Min(220, alpha * 3)));
        }
    }

    private void DrawPath(IReadOnlyList<Vec> path, Color colour, float thickness, int upTo = int.MaxValue)
    {
        int count = Math.Min(path.Count, upTo);
        if (count < 2) return;

        var previous = _camera.ToScreen(path[0]);
        for (int i = 1; i < count; i++)
        {
            var current = _camera.ToScreen(path[i]);
            _shapes.Line(previous, current, colour, thickness);
            previous = current;
        }
    }

    private void DrawBodies(Level level, float k)
    {
        foreach (var body in level.Bodies)
        {
            var centre = _camera.ToScreen(body.Centre);
            float radius = (float)body.Radius * k;

            // Le halo est proportionnel à la masse : il montre la PORTÉE plutôt que la
            // cause, et donne un second canal à la densité, qui n'était lisible que par
            // la couleur — un codage à canal unique qu'un joueur daltonien ne perçoit pas.
            float mass = (float)body.MassFor(PhysicsProfile.Current);
            float reach = radius * (2.2f + MathF.Min(2.2f, mass / 6000f));
            _shapes.Halo(centre, reach, new Color(120, 170, 255, 46));

            float hot = MathF.Min(1f, (float)body.Density / 4f);
            _shapes.Disc(centre, radius, new Color(
                (int)(120 + hot * 120), (int)(150 - hot * 60), (int)(230 - hot * 90)));
            _shapes.Ring(centre, radius, new Color(190, 215, 255, 120), 1.4f);

            // L'éclat du frôlement : bref, sur la surface concernée, il apprend au joueur
            // ce que « rasante » veut dire au moment exact où ça se produit.
            if (!_session.InFlight) continue;
            double gap = (_session.Satellite - body.Centre).Length - body.Radius;
            if (gap < Session.GrazeRadii * body.Radius)
                _shapes.Ring(centre, radius + 3, new Color(252, 211, 77,
                    (int)(190 * (1 - gap / (Session.GrazeRadii * body.Radius)))), 2.4f);
        }
    }

    private void DrawGate(Level level)
    {
        var top = _camera.ToScreen(new Vec(level.Target.X, level.Target.Y - level.Target.HalfHeight));
        var bottom = _camera.ToScreen(new Vec(level.Target.X, level.Target.Y + level.Target.HalfHeight));

        _shapes.Line(top, bottom, new Color(74, 222, 128), 3.5f);
        var jamb = new Vector2(9 * _camera.Scale, 0);
        _shapes.Line(top - jamb, top + jamb, new Color(74, 222, 128), 2.2f);
        _shapes.Line(bottom - jamb, bottom + jamb, new Color(74, 222, 128), 2.2f);
    }

    /// <summary>
    /// Le sonar. Chaque tir passé près de la balise cachée a laissé une marque à son
    /// point d'approche minimale, et ces marques persistent entre les tentatives : plus
    /// la marque est serrée, plus le tir est passé près. Deux marques suffisent à deviner
    /// de quel côté chercher — le joueur triangule au lieu de ratisser, ce qui est un jeu.
    /// </summary>
    private void DrawSonar()
    {
        foreach (var ping in _session.Pings)
        {
            float closeness = (float)(1 - ping.Distance / Session.SonarRange);
            var at = _camera.ToScreen(ping.At);
            _shapes.Ring(at, (9 + 26 * (1 - closeness)) * _camera.Scale,
                         new Color(199, 146, 234, (int)(60 + 120 * closeness)), 1.4f);
        }
    }

    private void DrawBeacons()
    {
        var level = _session.Level;
        float k = _camera.Scale;

        for (int i = 0; i < level.Visible.Count; i++)
        {
            var b = level.Visible[i];
            bool lit = i < _session.BeaconsLit.Length && _session.BeaconsLit[i];
            var colour = lit ? new Color(252, 211, 77) : new Color(252, 211, 77, 140);
            _shapes.Ring(_camera.ToScreen(b.Centre), (float)b.Radius * k, colour, lit ? 2.8f : 1.8f);
        }

        // La cachée ne se dessine qu'une fois DÉCOUVERTE — mais elle le reste ensuite,
        // y compris d'une partie à l'autre. Sa difficulté mesurée est la complexité de
        // la route, pas la recherche : la re-cacher n'ajouterait que du travail déjà
        // fait. L'aide RÉVÉLER est l'autre façon de la voir, et elle se paie.
        int hiddenIndex = level.Visible.Count;
        bool crossed = hiddenIndex < _session.BeaconsLit.Length && _session.BeaconsLit[hiddenIndex];
        bool known = _session.HiddenFound || _revealHidden;

        if (level.Hidden is { } h && known)
            _shapes.Ring(_camera.ToScreen(h.Centre), (float)h.Radius * k,
                         new Color(199, 146, 234, crossed ? 255 : 130), crossed ? 2.8f : 1.8f);
    }

    private void DrawPreview()
    {
        // 1,5 s de vol, sauf si le joueur a dépensé une aide. Tout le jeu tient dans le
        // dosage de cette valeur : à 20 s la trajectoire complète résout le niveau à sa
        // place et il ne reste qu'une recherche par dichotomie — d'où le plafonnement
        // du niveau à une étoile quand l'aide est utilisée.
        var path = _fullPreview ? FullPreview() : _session.Preview();
        DrawPath(path, new Color(94, 234, 212, _fullPreview ? 120 : 190), 1.7f);

        // La pointe du geste en cours, dessinée comme celles des fantômes : c'est ce qui
        // rend la comparaison immédiate. « Je suis dix pixels au-dessus du tir qui a
        // marché » se lit, alors que deux courbes qui se ressemblent ne se lisent pas.
        var launcher = _camera.ToScreen(_session.Level.Launcher);
        var tip = _camera.ToScreen(_aimPoint);
        _shapes.Line(launcher, tip, new Color(94, 234, 212, _fine ? 200 : 90), 1.2f);
        _shapes.Disc(tip, _fine ? 4f : 3f, new Color(94, 234, 212));
    }

    private List<Vec> FullPreview()
    {
        var full = new List<Vec>();
        new Integrator(PhysicsProfile.Current)
            .Fire(_session.Level, _session.AimAngle, _session.AimPower, full);
        return full;
    }

    private void DrawFlight()
    {
        // Le tir achevé s'estompe pour laisser lire la prévisualisation par-dessus, sans
        // disparaître : savoir OÙ le satellite s'est écrasé est ce qui permet de corriger.
        bool over = !_session.InFlight;
        DrawPath(_session.Path, new Color(56, 189, 248, over ? 110 : 200), over ? 1.5f : 1.9f,
                 _session.FlightIndex);

        if (over && _session.LastResult is { } r)
        {
            var colour = r.Outcome == ShotOutcome.Won ? new Color(74, 222, 128) : new Color(251, 113, 133);
            _shapes.Ring(_camera.ToScreen(_session.Satellite), 9f, colour, 2f);
            return;
        }

        var head = _camera.ToScreen(_session.Satellite);
        _shapes.Disc(head, 4.5f, new Color(56, 189, 248));
        _shapes.Halo(head, 16f, new Color(56, 189, 248, 90));
    }

    private void DrawLauncher(Level level)
    {
        var p = _camera.ToScreen(level.Launcher);
        float k = _camera.Scale;
        _shapes.Line(p + new Vector2(-7 * k, -15 * k), p + new Vector2(-7 * k, 15 * k), new Color(94, 234, 212), 4f);
        _shapes.Disc(p, 4.5f, new Color(94, 234, 212));
    }
}
