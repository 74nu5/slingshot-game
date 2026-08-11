# Slingshot

[![CI](https://github.com/74nu5/slingshot-game/actions/workflows/ci.yml/badge.svg)](https://github.com/74nu5/slingshot-game/actions/workflows/ci.yml)

Un jeu de puzzle gravitationnel. On lance un satellite depuis un bord de l'écran ; il doit
atteindre une porte à l'autre bord en exploitant la gravité d'astres de tailles et de
densités différentes. Essais illimités, pas de score de temps caché, pas de punition.

.NET 10 · MonoGame DesktopGL · Windows, Linux, macOS.

![Le jeu](capture-jeu.png)

---

## Ce que le dépôt contient d'inhabituel

Le code a été précédé d'une **note de conception**, et cette note a été tenue à jour
pendant l'écriture. Elle n'est pas une documentation *a posteriori* : elle contient un bac
à sable jouable dans le navigateur, les mesures qui ont tranché chaque décision, et
surtout la trace des décisions **révisées** — dont plusieurs que le code a corrigées.

**[`rapport-conception.html`](rapport-conception.html)** — ouvrir dans un navigateur.
Treize sections, un simulateur, une banque de trente niveaux notés.

Quelques exemples de ce qu'elle enregistre :

- Trois métriques de difficulté ont été essayées et rejetées avant que la bonne — le
  disque inscrit maximal dans l'espace du geste, en pixels de souris — ne s'impose.
- L'agrégation `0,6 × pire axe + 0,4 × moyenne` a été retenue après avoir mesuré que
  toute somme pondérée autorise la compensation, quels que soient les poids.
- Le portage du prototype vers C# a régressé d'un facteur sept avant qu'on ne trouve
  pourquoi ; la correction et sa mesure sont dans la section 12.
- Le repli des accents dans la police bitmap, la clé de sauvegarde dérivée de la
  géométrie, le tir qui partait au relâchement de n'importe quel clic : chaque défaut
  trouvé en jouant a sa fiche, avec sa cause.

## Architecture

```
Slingshot.Core          C# pur, zéro dépendance. Le vrai jeu.
  PhysicsProfile.cs     constantes versionnées — G, ε, dt, modèle de masse
  Integrator.cs         Velocity Verlet, double, collisions segment-contre-forme
  Level.cs              niveau + fiche de difficulté + empreinte géométrique
  Solver*.cs            balayage, par, bassins, routes, notation
  Generator.cs          tirage, entonnoir de rejets, composition par bandes
  LevelBank.cs          banque JSON, avec rapport de divergence de profil
  Session.cs            un niveau en cours : tir, fantômes, sonar, périastre
  Progress.cs           la sauvegarde et sa politique de migration
  Telemetry.cs          le journal des tentatives et ses corrélations

Slingshot.Core.Tests    66 tests
Slingshot.Bake          console, hors jeu livré : produit et note la banque
Slingshot.Game          MonoGame — rendu, entrées, interface, audio
```

Deux propriétés que le projet s'impose :

**`Core` ne dépend de rien.** Ni de MonoGame, ni du système de fichiers pour ce qui
compte. C'est ce qui rend la physique, le solveur, la progression et l'instrumentation
testables, et ce qui permettra un éditeur de niveaux embarquant le solveur.

**Aucun pipeline de contenu, aucun fichier d'actif.** Formes, police 5×7 et sept sons sont
fabriqués en mémoire au démarrage. Zéro friction MGCB entre les trois systèmes.

## Construire et jouer

```bash
dotnet run --project Slingshot.Game -c Release
```

| Geste | Effet |
| --- | --- |
| Glisser | ajuster la visée — **relatif**, chaque tir repart du précédent |
| Clic sans bouger | refaire le tir précédent à l'identique |
| **Maj** maintenu | visée fine, sensibilité divisée par sept |
| Molette | zoom vers le curseur |
| Clic droit glissé | déplacer la vue |
| **1** | recadrer |
| **Espace** | accélérer le vol |
| **R** | relance instantanée, même en plein vol |
| **Échap** | remonter d'un écran |

## L'atelier

```bash
dotnet test                                                  # 66 tests
dotnet run --project Slingshot.Bake -c Release -- --verify    # recuit les niveaux témoins
dotnet run --project Slingshot.Bake -c Release -- --generate 300
dotnet run --project Slingshot.Bake -c Release -- --report    # difficulté prédite vs réelle
```

`--report` est le livrable de la tranche verticale, et le seul endroit du projet où le
modèle de difficulté rencontre un joueur. Tout l'appareil de mesure — trois axes, note de
complétion, score de bizarrerie — est **prédictif**, calibré sur la distribution des
niveaux générés, c'est-à-dire sur lui-même. C'est une cohérence interne, pas une
validation. Le rapport corrèle la difficulté prédite au nombre de tentatives réelles ;
Spearman fait foi, parce que le modèle prétend *classer* les niveaux, pas prédire un
nombre d'essais.

Il refuse de conclure sous dix niveaux, et exclut les abandons : leur « nombre de
tentatives avant réussite » n'existe pas, et le remplacer par le total transformerait le
niveau que personne n'a fini en niveau facile.

## Où en est le projet

Fait : cœur physique, solveur, générateur, banque JSON, jeu jouable du menu au bilan,
interface maison, sauvegarde versionnée, instrumentation.

Reste : le **contenu** — mais pas avant d'avoir lu un premier rapport. Écrire soixante
niveaux sur un modèle de difficulté jamais confronté à un joueur est précisément l'erreur
que la note de conception passe treize sections à éviter.
