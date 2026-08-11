// --shot <fichier.png> [--panel liste|modale] : joue une séance scriptée, écrit une
// image et sort. Sans argument : le jeu normal.

using Slingshot.Game;

var at = Array.IndexOf(args, "--shot");
var shot = at >= 0 && at + 1 < args.Length ? args[at + 1] : null;

var panelAt = Array.IndexOf(args, "--panel");
var panel = panelAt >= 0 && panelAt + 1 < args.Length ? args[panelAt + 1] : null;

using var game = new SlingshotGame(shot, panel);
game.Run();