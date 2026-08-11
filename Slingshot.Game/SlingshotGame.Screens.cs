namespace Slingshot.Game;

using Microsoft.Xna.Framework;

using Slingshot.Core;

/// <summary>
///     Les quatre écrans de la boucle complète. Chacun est une fonction appelée à chaque
///     image : aucun état de widget à synchroniser, aucun cycle de vie. C'est tout
///     l'intérêt du mode immédiat, et c'est ce qui permet d'en ajouter un cinquième sans
///     rien casser.
/// </summary>
public sealed partial class SlingshotGame
{
    private static readonly Color Ink = new(219, 228, 243);
    private static readonly Color Faint = new(139, 154, 181);
    private static readonly Color Muted = new(95, 111, 140);
    private static readonly Color Off = new(61, 81, 119);
    private static readonly Color Accent = new(94, 234, 212);
    private static readonly Color Gold = new(252, 211, 77);
    private static readonly Color Violet = new(199, 146, 234);

    private static readonly (Stars Flag, string Name)[] StarList =
    [
        (Stars.Arrival, "ARRIVEE"), (Stars.Speed, "VITESSE"),
        (Stars.Beacons, "BALISES"), (Stars.Hidden, "CACHEE"),
    ];

    /// <summary>Les modales viennent en premier — elles doivent capter l'entrée avant le reste.</summary>
    private void BuildInterface()
    {
        var canvas = new Box(0, 0, CanvasWidth, CanvasHeight);

        if (this.showQuit)
        {
            var choice = this.ui.Modal(canvas, "QUITTER", "ABANDONNER LA PARTIE ?", "RESTER", "QUITTER");
            switch (choice)
            {
                case 0:
                    this.showQuit = false;
                    break;
                case 1:
                    this.Exit();
                    break;
            }
        }

        switch (this.screen)
        {
            case Screen.Title:
                this.BuildTitle(); break;
            case Screen.Levels:
                this.BuildLevels(); break;
            case Screen.Play:
                this.BuildPlay(); break;
            case Screen.Debrief:
                this.BuildDebrief(canvas); break;
        }
    }

    // ───────────────────────────── 1 · menu ─────────────────────────────

    private void BuildTitle()
    {
        var panel = new Box((CanvasWidth / 2f) - 150, 190, 300, 270);
        this.ui.Panel(panel);

        this.ui.LabelCentred(new(panel.X, panel.Y + 30, panel.W, 28), "SLINGSHOT", 3, Accent);
        this.ui.LabelCentred(new(panel.X, panel.Y + 60, panel.W, 14), "UNE QUESTION DE GRAVITE", 1, Muted);

        this.ui.LabelCentred(new(panel.X, panel.Y + 92, panel.W, 16),
            $"{this.progress.TotalStars} / {this.bank.Length * 4} ETOILES", 1, Gold);

        var row = new Box(panel.X + 40, panel.Y + 122, panel.W - 80, 30);
        var next = this.progress.FirstUnfinished(this.bank);

        if (this.ui.Button(row, this.progress.TotalStars == 0 ? "COMMENCER" : $"CONTINUER  NIVEAU {next + 1}"))
        {
            this.LoadLevel(next);
            this.screen = Screen.Play;
        }

        if (this.ui.Button(row.Row(1, 30, 8), "CHOISIR UN NIVEAU"))
            this.screen = Screen.Levels;
        if (this.ui.Button(row.Row(2, 30, 8), "QUITTER"))
            this.showQuit = true;

        this.ui.LabelCentred(new(panel.X, panel.Bottom - 26, panel.W, 14),
            $"PHYSIQUE V{PhysicsProfile.Current.Version}  -  {this.bank.Length} NIVEAUX", 1, Muted);
    }

    // ──────────────────────── 2 · sélection de niveau ────────────────────────

    private void BuildLevels()
    {
        var panel = new Box(310, 120, 660, 400);
        this.ui.Panel(panel, "CHOISIR UN NIVEAU");

        var area = new Box(panel.X + 16, panel.Y + 28, panel.W - 32, 300);

        foreach (var (index, cell) in this.ui.Grid(area, this.bank.Length, 6, 54, this.levelScroll))
        {
            var level = this.bank[index];
            var done = this.progress.On(level);

            // La difficulté est la même information que dans la banque, mais teintée :
            // le joueur n'a pas à lire un nombre pour savoir dans quoi il s'engage.
            var tint = level.Difficulty.ToFinish >= 4 ? new(251, 113, 133)
                : level.Difficulty.ToFinish >= 3 ? Gold
                : level.Difficulty.ToFinish >= 2 ? Accent
                : new(74, 222, 128);

            if (this.ui.Tile(cell, $"{index + 1}", $"{done.StarCount}/4   D{level.Difficulty.ToFinish:0.0}", done.StarCount > 0 ? Gold : tint, index == this.levelIndex))
            {
                this.LoadLevel(index);
                this.screen = Screen.Play;
            }
        }

        var footer = new Box(panel.X + 16, panel.Bottom - 42, panel.W - 32, 28);
        this.ui.Label(footer.Min + new Vector2(0, 10),
            $"{this.progress.TotalStars} / {this.bank.Length * 4} ETOILES", 1, Gold);

        if (this.ui.Button(new(footer.Right - 206, footer.Y, 100, 28), "MENU"))
            this.screen = Screen.Title;
        if (this.ui.Button(new(footer.Right - 100, footer.Y, 100, 28), "JOUER"))
            this.screen = Screen.Play;
    }

    // ───────────────────────────── 3 · jeu ─────────────────────────────

    private void BuildPlay()
    {
        var level = this.session.Level;

        // La famille est passée en seconde ligne : « DOUBLE-FRONDE+RASANTE » débordait
        // derrière le panneau des étoiles. Une ligne dont la longueur dépend des données
        // ne peut pas partager sa hauteur avec un voisin fixe.
        var header = new Box(16, 14, 396, 40);
        this.ui.Panel(header);
        this.ui.Label(header.Min + new Vector2(10, 9),
            $"NIVEAU {this.levelIndex + 1}/{this.bank.Length}  BANDE {level.Band}", 2);

        this.ui.Label(header.Min + new Vector2(10, 26),
            $"{level.Difficulty.Family}  TERMINER {level.Difficulty.ToFinish:0.0}  " +
            $"COMPLETER {level.Difficulty.ToComplete}  PAR {level.Par:0.00}S  {this.session.Attempts} TIRS", 1, Faint);

        this.DrawStarRow(new(header.Right + 10, 14, 216, 40), this.session.Earned | this.progress.On(level).Earned, null);
        this.DrawAimReadout(new(16, 60, 396, 32));

        this.BuildSidePanel();

        this.ui.Label(new(16, CanvasHeight - 20),
            "GLISSER = VISER   CLIC SEUL = MEME TIR   MAJ = VISEE FINE   MOLETTE = ZOOM   " +
            "CLIC DROIT = DEPLACER   1 = RECADRER   ESPACE = ACCELERER   R = RELANCER   ECHAP = LISTE",
            1, Muted);
    }

    /// <summary>
    ///     Les deux nombres du tir : celui qu'on prépare, et celui qu'on vient de faire.
    /// 
    ///     Les fantômes montrent la forme de chaque essai, jamais l'entrée qui l'a produite.
    ///     Sans ces nombres, « recommencer le même tir avec un peu moins de force » n'est
    ///     pas une pensée que le joueur peut avoir : il ne peut que retâtonner à l'œil, ce
    ///     que les fantômes étaient justement censés lui épargner.
    /// 
    ///     L'écart est affiché en plus des valeurs, parce que c'est LUI qu'on manipule : sur
    ///     la cinquantième tentative, personne ne compare 284 à 271, on lit « +13 ».
    /// </summary>
    private void DrawAimReadout(Box area)
    {
        this.ui.Panel(area);

        // Angle d'élévation : l'axe des y descend à l'écran, on le renverse pour
        // l'affichage, sans quoi viser vers le haut donnerait un angle négatif.
        var angle = -this.session.AimAngle * 180 / Math.PI;
        this.ui.Label(area.Min + new Vector2(10, 6),
            $"VISEE {angle,6:0.0} DEG   FORCE {this.session.AimPower,5:0}", 1, Accent);

        if (this.session.Attempts == 0)
        {
            this.ui.LabelRight(new(area.X, area.Y + 6, area.W - 10, 10), "PREMIER TIR", 1, Muted);
            return;
        }

        var lastAngle = -this.session.LastAngle * 180 / Math.PI;
        this.ui.Label(area.Min + new Vector2(10, 18),
            $"DERNIER{lastAngle,6:0.0} DEG        {this.session.LastPower,5:0}", 1, Faint);

        double dAngle = angle - lastAngle, dPower = this.session.AimPower - this.session.LastPower;
        var same = Math.Abs(dAngle) < 0.05 && Math.Abs(dPower) < 0.5;

        this.ui.LabelRight(new(area.X, area.Y + 18, area.W - 10, 10),
            same ? "MEME TIR" : $"{dAngle,+0:+0.0;-0.0} DEG   {dPower,+0:+0;-0}", 1,
            same ? Muted : Gold);
    }

    /// <summary>
    ///     Le panneau de confort, rétractable.
    /// 
    ///     La porte d'arrivée est au bord droit du monde et le panneau était au bord droit
    ///     de l'écran : il masquait exactement ce que le joueur vise. Le réflexe serait de
    ///     déplacer le panneau — mais le bord gauche cache le lanceur, et le bas cache les
    ///     trajectoires rasantes. Aucune position n'est libre dans un jeu dont l'action
    ///     occupe tout le cadre.
    /// 
    ///     Il se replie donc en une languette, et l'état est SAUVEGARDÉ : un joueur qui
    ///     préfère l'écran nu ne doit pas avoir à le redemander à chaque lancement.
    /// </summary>
    private void BuildSidePanel()
    {
        const float Width = 188, Tab = 18;
        var open = this.progress.Settings.SidePanel;

        var tab = new Box(CanvasWidth - Tab - 12, 14, Tab, 40);
        if (this.ui.Button(tab, open ? ">" : "<"))
            this.progress.Settings = this.progress.Settings with { SidePanel = !open };

        if (!open)
            return;

        var side = new Box(tab.X - Width - 6, 14, Width, 300);
        this.ui.Panel(side, "CONFORT");

        var row = new Box(side.X + 12, side.Y + 24, side.W - 24, 24);
        this.SetGhosts(this.ui.Toggle(row, "FANTOMES", this.progress.Settings.Ghosts));
        this.SetFollow(this.ui.Toggle(row.Row(1, 24, 2), "SUIVI CAMERA", this.progress.Settings.CameraFollow));

        this.camera.Zoom = this.ui.Slider(row.Row(2, 30, 6), "ZOOM", this.camera.Zoom, Camera.ZoomMin, Camera.ZoomMax, "X");

        var volume = this.ui.Slider(row.Row(3, 30, 6), "VOLUME", (float)this.progress.Settings.Volume, 0f, 1f);

        if (Math.Abs(volume - this.progress.Settings.Volume) > 1e-4)
        {
            this.progress.Settings = this.progress.Settings with { Volume = volume };
            this.audio.Volume = volume;
        }

        var buttons = row.Row(5, 26, 4);
        var half = (buttons.W - 6) / 2;
        if (this.ui.Button(new(buttons.X, buttons.Y, half, buttons.H), "RELANCER"))
            this.session.Retry();
        if (this.ui.Button(new(buttons.X + half + 6, buttons.Y, half, buttons.H), "EFFACER"))
            this.session.ClearGhosts();

        var nav = row.Row(6, 26, 4);
        var third = (nav.W - 12) / 3;
        if (this.ui.Button(new(nav.X, nav.Y, third, nav.H), "<"))
            this.LoadLevel(this.levelIndex - 1);

        if (this.ui.Button(new(nav.X + third + 6, nav.Y, third, nav.H), "LISTE"))
            this.screen = Screen.Levels;
        if (this.ui.Button(new(nav.X + (2 * (third + 6)), nav.Y, third, nav.H), ">"))
            this.LoadLevel(this.levelIndex + 1);

        this.BuildAids(new(side.X + 12, side.Bottom - 60, side.W - 24, 50));
    }

    /// <summary>
    ///     Les aides consommables. Chacune plafonne le niveau à l'étoile d'arrivée — c'est
    ///     écrit sur l'écran, pas caché dans un manuel : un joueur qui dépense une aide sans
    ///     savoir ce qu'elle coûte se sentirait volé au bilan.
    /// 
    ///     Les trois autres étoiles restent gagnables plus tard, sans aide, sur le même
    ///     niveau. C'est ce qui rend l'aide acceptable : elle débloque, elle ne remplace pas.
    /// </summary>
    private void BuildAids(Box area)
    {
        this.ui.Label(area.Min, this.session.Assisted ? "AIDE UTILISEE - MAX 1 ETOILE" : "AIDES - MAX 1 ETOILE",
            1, this.session.Assisted ? Gold : Muted);

        var row = new Box(area.X, area.Y + 12, area.W, 24);
        var half = (row.W - 6) / 2;

        var previews = this.progress.Count(Aid.FullPreview);
        var reveals = this.progress.Count(Aid.RevealHidden);

        if (this.ui.Button(new(row.X, row.Y, half, row.H), $"TRACE {previews}", !this.fullPreview && previews > 0)
            && this.progress.Consume(Aid.FullPreview))
        {
            this.fullPreview = true;
            this.session.UseAid();
        }

        var possible = this.session.Level.Hidden is not null;

        if (this.ui.Button(new(row.X + half + 6, row.Y, half, row.H), $"BALISE {reveals}",
                possible && !this.revealHidden && reveals > 0)
            && this.progress.Consume(Aid.RevealHidden))
        {
            this.revealHidden = true;
            this.session.UseAid();
        }
    }

    // ───────────────────────── 4 · bilan de fin de niveau ─────────────────────────

    /// <summary>
    ///     L'écran de fin. Il fait trois choses : dire ce qui a été gagné, distinguer ce qui
    ///     est NOUVEAU de ce qui était déjà acquis, et rendre la main. La distinction n'est
    ///     pas décorative — sans elle, rejouer un niveau déjà terminé affiche exactement le
    ///     même écran qu'une première réussite, et le joueur ne sait plus s'il a progressé.
    /// </summary>
    private void BuildDebrief(Box canvas)
    {
        var level = this.session.Level;
        var earned = this.progress.On(level);
        var result = this.session.LastResult;

        this.ui.Shade(canvas, new(4, 6, 12, 180));

        var panel = new Box(canvas.Centre.X - 210, 190, 420, 268);
        this.ui.Panel(panel);

        this.ui.LabelCentred(new(panel.X, panel.Y + 24, panel.W, 22),
            this.newStars == Stars.None ? "DEJA FAIT" : "NIVEAU TERMINE", 2, Accent);

        this.ui.LabelCentred(new(panel.X, panel.Y + 46, panel.W, 14),
            $"NIVEAU {this.levelIndex + 1}  -  {this.session.Attempts} TIRS", 1, Muted);

        this.DrawStarRow(new(panel.X + 24, panel.Y + 68, panel.W - 48, 62), earned.Earned, this.newStars);

        // Le chronomètre : le temps du tir contre le par, et la marge accordée. C'est le
        // seul endroit où le joueur voit à quoi tenait l'étoile de vitesse.
        var time = result?.Time ?? 0;
        var chrono = new Box(panel.X + 24, panel.Y + 146, panel.W - 48, 40);
        this.ui.Separator(new(chrono.X, chrono.Y - 6, chrono.W, 2));

        this.ui.Label(new(chrono.X, chrono.Y + 8), $"VOL {time:0.00}S", 2, Ink);
        this.ui.LabelRight(new(chrono.X, chrono.Y, chrono.W, 22),
            $"PAR {level.Par:0.00}S   SEUIL {level.Par * Level.SpeedMargin:0.00}S", 1, Faint);

        var ratio = level.Par > 0 ? (float)Math.Clamp(time / (level.Par * Level.SpeedMargin), 0, 1.2) : 0;
        this.ui.Gauge(new(chrono.X, chrono.Y + 26, chrono.W, 5), ratio,
            earned.Earned.HasFlag(Stars.Speed) ? Gold : Off);

        if (this.session.Assisted)
        {
            this.ui.LabelCentred(new(panel.X, panel.Y + 192, panel.W, 14),
                "AIDE UTILISEE — NIVEAU PLAFONNE A UNE ETOILE", 1, Gold);
        }

        var buttons = new Box(panel.X + 24, panel.Bottom - 44, panel.W - 48, 28);
        var third = (buttons.W - 16) / 3;

        if (this.ui.Button(new(buttons.X, buttons.Y, third, buttons.H), "REJOUER"))
        {
            this.LoadLevel(this.levelIndex);
            this.screen = Screen.Play;
        }

        if (this.ui.Button(new(buttons.X + third + 8, buttons.Y, third, buttons.H), "LISTE"))
            this.screen = Screen.Levels;

        var last = this.levelIndex + 1 >= this.bank.Length;

        if (this.ui.Button(new(buttons.X + (2 * (third + 8)), buttons.Y, third, buttons.H),
                last ? "MENU" : "SUIVANT"))
        {
            if (last)
            {
                this.screen = Screen.Title;
            }
            else
            {
                this.LoadLevel(this.levelIndex + 1);
                this.screen = Screen.Play;
            }
        }

        // Le carillon des étoiles nouvelles, une seule fois par bilan.
        if (this.chimeArmed && this.newStars != Stars.None)
            this.audio.Star();
        this.chimeArmed = false;
    }

    /// <summary>
    ///     La rangée des quatre étoiles. <paramref name="fresh" /> marque celles qui viennent
    ///     d'être gagnées ; passer <c>null</c> désactive la distinction, ce que fait le
    ///     bandeau de jeu où elle n'aurait pas de sens.
    /// </summary>
    private void DrawStarRow(Box area, Stars earned, Stars? fresh)
    {
        this.ui.Panel(area);
        var wide = area.H > 50;
        var slot = area.W / StarList.Length;
        float radius = wide ? 15 : 8;

        for (var i = 0; i < StarList.Length; i++)
        {
            var (flag, name) = StarList[i];
            var got = earned.HasFlag(flag);
            var isNew = got && (fresh?.HasFlag(flag) ?? false);

            var cell = new Box(area.X + (i * slot), area.Y, slot, area.H);
            var colour = !got ? Off : flag == Stars.Hidden ? Violet : Gold;

            this.ui.Star(new(cell.Centre.X, cell.Y + radius + 8), radius, colour, got);
            this.ui.LabelCentred(new(cell.X, cell.Y + (wide ? 40 : 24), cell.W, 14), name, 1, colour);

            if (wide && isNew)
                this.ui.LabelCentred(new(cell.X, cell.Y + 52, cell.W, 12), "NOUVEAU", 1, Accent);
        }
    }
}