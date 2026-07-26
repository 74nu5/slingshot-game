using Slingshot.Core;

namespace Slingshot.Core.Tests;

public class SettingsDefaultTests
{
    /// <summary>
    /// Une sauvegarde écrite AVANT l'ajout d'un réglage ne contient pas sa clé. Elle doit
    /// alors prendre la valeur par défaut, pas <c>false</c> : un booléen manquant qui vaut
    /// faux désactive silencieusement une fonctionnalité chez les joueurs déjà installés,
    /// et c'est un défaut qu'on ne voit jamais en développement puisqu'on part d'un
    /// fichier neuf.
    /// </summary>
    [Fact]
    public void AnAbsentSettingFallsBackToItsDefaultNotToFalse()
    {
        const string old = """
        { "formatVersion": 1, "physicsVersion": 1, "unlockedWorlds": 1,
          "cosmetics": [], "settings": { "ghosts": true, "cameraFollow": true, "volume": 0.7 },
          "aids": {}, "levels": {} }
        """;

        var p = Progress.Deserialize(old);
        Assert.True(p.Settings.SidePanel);
        Assert.True(p.Settings.Ghosts);
    }
}
