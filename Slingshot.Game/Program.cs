// --shot <fichier.png> [--panel liste|modale] : joue une séance scriptée, écrit une
// image et sort. Sans argument : le jeu normal.
int at = Array.IndexOf(args, "--shot");
string? shot = at >= 0 && at + 1 < args.Length ? args[at + 1] : null;

int panelAt = Array.IndexOf(args, "--panel");
string? panel = panelAt >= 0 && panelAt + 1 < args.Length ? args[panelAt + 1] : null;

using var game = new Slingshot.Game.SlingshotGame(shot, panel);
game.Run();
