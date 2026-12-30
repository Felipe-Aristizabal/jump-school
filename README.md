# Jump School

![Seven small characters race through a level of ground, gaps and spikes. Some reach the flag, some fall.](docs/images/race.gif)

*The six pupils of the study race against the green player. In this film a network plays the green one too.*

**Six pupils learned to jump through levels. They had the same network, the same rewards and the same time. Only the
levels they practised on were different.** Who can play a level that nobody has ever seen? Race against them, watch them,
or play while a seventh network rebuilds the level under your feet.

Behind the game is a study: six kinds of practice, ten runs of each, the same tests for all of them. **The answer: variety
teaches.** A pupil that practised on one level wins 4 % of the levels it has never seen. A pupil that got a new random level
every time wins 67 %. Choosing the levels more cleverly, even with an opponent that rebuilds them, was not clearly better.
All of it runs on one laptop with free tools.

[Play it](#play-it) · [How a pupil learns](#how-a-pupil-learns) · [The study](#the-study) · [Results](#results) ·
[The game](#the-game) · [Build it yourself](#build-it-yourself) · [Credits and licences](#credits-and-licences)

## Play it

Download `JumpSchool-Windows.zip` from the [releases](../../releases), unpack it and start `JumpSchool.exe`.

| | What you do | What the networks do |
| :--- | :--- | :--- |
| **Race** | Reach the flag before six pupils. After a fall you may try again. | They play the same level with what they learned in the study. |
| **Watch** | Lean back. | Six pupils play one new level after the other. |
| **Versus** | Reach the flag before one pupil, while the level changes. | A network places blocks and spikes against you. It warns you first, and it may never make the level impossible. |

Run with <kbd>A</kbd> and <kbd>D</kbd> or the arrow keys and jump with <kbd>Space</kbd>, or use a gamepad. A longer press
is a higher jump. There are seven levels made by hand and as many new ones as you like. The report card in the menu shows
how good every pupil is. The game speaks English and Spanish.

## How a pupil learns

```mermaid
%%{init: {"theme": "base", "themeVariables": {"primaryColor": "#DFF6F5", "primaryTextColor": "#2B3044", "primaryBorderColor": "#2B3044", "lineColor": "#9F5A52"}}}%%
flowchart LR
    picker["Kind of practice<br>chooses a level"] --> level["Level<br>16 pupils at once"]
    level --> sees["Sees<br>17 rays, its speed,<br>the way to the flag"]
    sees --> network["Network<br>2 layers of 256"]
    network --> does["Does<br>left, right or stay,<br>jump or not"]
    does --> level
    level --> reward["Reward<br>way, flag, death"]
    reward --> ppo["PPO<br>changes the network"]
    ppo --> network
    classDef tested fill:#F4B41B,color:#2B3044,stroke:#2B3044
    class picker tested
```

- **It does not see a picture.** It feels its way with 17 rays that tell ground, spikes and the flag apart. It also knows
  its speed, whether it stands, and where the flag is. Ten times per second it decides where to run and whether to jump.
- **The reward** is 0.05 for every tile of the way to the flag, 1 for the flag and minus 0.25 for dying. The way is
  measured along moves that are really possible, not as a straight line through the walls.
- **Learning** is PPO, the usual method of [ML-Agents](https://github.com/Unity-Technologies/ml-agents), with the
  [same settings](training/configs/trainer.yaml) for everybody.
- **Levels** come from a [generator](game/Assets/_JumpSchool/Scripts/Model/Levels/LevelGenerator.cs) with eleven kinds of
  obstacles. Before a level is used, a search through
  [all possible jumps](game/Assets/_JumpSchool/Scripts/Model/Levels/LevelRoutes.cs) checks that its flag can be reached.
- **Only the yellow box is different** from pupil to pupil. That is the whole study.

## The study

*What should an agent practise on, so that it can play levels it has never seen?* An agent that always plays the same
level can learn its jumps by heart. [Cobbe et al.](https://arxiv.org/abs/1912.01588) showed that it takes many different
levels before an agent learns to play instead. But are random levels the best practice, or can somebody choose better ones?

| Kind of practice | What the pupil plays |
| :--- | :--- |
| One level | The same level in every episode. Each run has its own level. |
| 100 levels | A fixed set of 100 levels. Each run has its own set. |
| **Random levels** | A new random level in every episode. The others are compared with this one. |
| Rising difficulty | New random levels that start easy. After half of the time they are as hard as those of the others. |
| Learnable levels | Half new random levels, half levels that the pupils win only sometimes. The idea and the score come from ["No Regrets"](https://arxiv.org/abs/2408.15099). |
| Opponent | New random levels, and a second network changes them during play. As in [PAIRED](https://arxiv.org/abs/2012.02096), it is rewarded when a rival team does better than the pupils, so impossible levels do not pay. |

**How it is judged.**

- **Same amount of practice.** Every run has 5 million decisions. There are ten runs of each kind with different random
  numbers, 60 in total, because single runs of reinforcement learning differ a lot.
- **Same tests.** The main one is 200 new levels that no pupil has practised. The others are 100 harder levels, the seven
  levels made by hand, and the tenth of the new levels that was hardest for each run.
- **Success** is the share of all tries that reach the flag within 20 seconds.
- **Honest numbers.** The value of a kind of practice is the mean of its middle half of runs, and its 95 % interval comes
  from drawing runs again and again, as [Agarwal et al.](https://arxiv.org/abs/2108.13264) recommend. "Better" or "worse"
  is only said when chance is an unlikely reason.
- **No choice afterwards.** The question, the tests and the main measure stand in [one file](training/configs/study.yaml)
  that was committed before the first run.

## Results

**Variety teaches. A pupil that saw a new level every time wins 67 % of the levels that nobody has practised, a pupil that
saw only one level wins 4 %. Cleverer ways to choose the levels were not clearly better than random ones.**

![Four charts, one per test, with the share of tries that reached the flag for each kind of practice](training/reports/figures/tests.png)

A grey dot is one run, a blue dot is the value of the ten runs with its 95 % interval, and the dashed line marks random
levels.

<!-- results -->
| Practice | Unseen levels | Unseen hard levels | Hand-made levels | Hardest tenth |
| --- | ---: | ---: | ---: | ---: |
| One level | 4 % (2 to 8) | 2 % (1 to 5) | 4 % (1 to 11) | 0 % (0 to 0) |
| 100 levels | 59 % (56 to 61) | 38 % (36 to 39) | 20 % (16 to 25) | 2 % (1 to 5) |
| Random levels | 67 % (66 to 69) | 45 % (42 to 48) | 21 % (19 to 25) | 2 % (1 to 3) |
| Rising difficulty | 65 % (63 to 67) | 44 % (42 to 46) | 15 % (14 to 17) | 2 % (1 to 3) |
| Learnable levels | 68 % (64 to 70) | 47 % (43 to 50) | 20 % (17 to 22) | 2 % (2 to 4) |
| Opponent | 68 % (67 to 70) | 47 % (45 to 49) | 24 % (21 to 27) | 3 % (2 to 6) |
| *Hand-written bot, no learning* | 6 % | 1 % | 14 % |  |
<!-- /results -->

- **One level teaches one level.** Its pupils are no better on new levels than a bot with fixed rules that never learned
  anything. More practice does not help either: they win 6 % after one million steps and 4 % after five.
- **100 levels are good, new ones are better.** On unseen levels, each of the ten runs with random levels beat each of the
  ten with 100 levels.
- **An easy start did not help.** Rising difficulty ends a little below random levels on new levels, 65 % against 67 %, and
  further below on the hand-made ones, 15 % against 21 %. Its pupils had half as much practice at the full difficulty.
- **Clever choices did not beat random levels.** Learnable levels and the opponent win 68 %. There is no clear difference to
  random levels in any of the four tests. The opponent also takes about twice the computing time, because a rival team
  and the network that changes the levels have to learn too. This project began with the hope that such an opponent makes
  better pupils. Here it did not.
- **The levels made by hand show the limit.** They combine obstacles in ways that the generator rarely does, and even the
  best kind of practice wins only 24 % there. None of the 60 pupils ever won Level 6, although the search through all jumps
  finds a way.

<!-- comparison -->
| Compared with random levels | Unseen levels | Unseen hard levels | Hand-made levels | Hardest tenth |
| --- | --- | --- | --- | --- |
| One level | worse (0 %) | worse (0 %) | worse (6 %) | worse (10 %) |
| 100 levels | worse (0 %) | worse (3 %) | no clear difference (40 %) | no clear difference (61 %) |
| Rising difficulty | worse (19 %) | no clear difference (42 %) | worse (9 %) | no clear difference (54 %) |
| Learnable levels | no clear difference (55 %) | no clear difference (59 %) | no clear difference (38 %) | no clear difference (68 %) |
| Opponent | no clear difference (61 %) | no clear difference (72 %) | no clear difference (68 %) | no clear difference (71 %) |
<!-- /comparison -->

The number in brackets is the chance that a run of this kind beats a run with random levels. If there were no difference,
it would be one half.

![Six charts, one per kind of practice, with the success on new levels after each million steps](training/reports/figures/curves.png)

Success on the first 100 of the unseen levels while the pupils learn. The grey lines are the other kinds of practice.

### What this study cannot tell

- **Whether the order stays the same with more practice.** The pupils still got better at the end, those with random levels
  from 64 % to 66 % in the last million steps.
- **Whether there is a small difference.** Runs of the same kind differ by up to 15 points. Ten of them show a big
  difference, not one of a point or two. The intervals are not corrected for the number of comparisons.
- **How good each idea can be.** Every kind of practice was tried with one setting. An opponent with better settings may do
  better.
- **Who is best at the hardest levels.** The hardest tenth was too hard for everybody, so this test separates nobody.
- **What happens in other games.** This is one game, one size of network and one way to learn.

## The game

### Clean architecture

```mermaid
%%{init: {"theme": "base", "themeVariables": {"primaryColor": "#DFF6F5", "primaryTextColor": "#2B3044", "primaryBorderColor": "#2B3044", "lineColor": "#9F5A52"}}}%%
flowchart LR
    view["View<br>pages, camera, sound, effects"] --> model["Model<br>levels, jumps, episodes,<br>ways to play, practice"]
    controller["Controller<br>keys, networks, the bot,<br>who plays on which level"] --> model
    trainer["Python trainer"] -.-> controller
    classDef core fill:#CB815E,color:#2B3044,stroke:#2B3044
    class model core
```

An arrow means "knows". The practice of the study runs without a screen, so the rules must work without anything that can
be seen. The model knows neither pages nor keys nor networks. Every layer is an assembly of its own, so a wrong arrow does
not compile. The SOLID principles in practice:

- **Single responsibility.** [`LevelMoves`](game/Assets/_JumpSchool/Scripts/Model/Levels/LevelMoves.cs) knows how a jump
  ends, [`LevelRoutes`](game/Assets/_JumpSchool/Scripts/Model/Levels/LevelRoutes.cs) where a series of jumps leads and
  [`LevelGenerator`](game/Assets/_JumpSchool/Scripts/Model/Levels/LevelGenerator.cs) what a level is made of.
- **Open for more.** A new kind of practice is one class that implements
  [`ILevelPicker`](game/Assets/_JumpSchool/Scripts/Model/Practice/ILevelPicker.cs). A new obstacle is an `ILevelFeature`, a
  new way to play an [`IGameMode`](game/Assets/_JumpSchool/Scripts/Model/Sessions/GameModes.cs).
- **Substitution.** A person, a network and a bot with fixed rules are all an
  [`IPlayerBrain`](game/Assets/_JumpSchool/Scripts/Controller/Brains/BrainRegistry.cs). They press the same buttons of the
  same body, so nobody can jump higher than you.
- **Small interfaces.** A level picker gets a difficulty and gives a level. It never sees a pupil.
- **Dependency inversion.** The brains ask an
  [`INetworkLibrary`](game/Assets/_JumpSchool/Scripts/Controller/Networks/NetworkLibrary.cs) for a network and do not know
  where it is stored.

### Folders

```text
├── game                         the Unity project
│   └── Assets
│       ├── _JumpSchool          everything that belongs to this game
│       │   ├── Art              fonts, pictures of the interface, tiles
│       │   ├── Audio            effects and music
│       │   ├── Data             the body of a player, the results that the game shows, sounds
│       │   ├── Localization     languages and texts
│       │   ├── NeuralNetworks   the six pupils and the level changer
│       │   ├── Prefabs          pages and their parts, levels, players
│       │   ├── Scenes           the menu, seven levels, a template for more
│       │   ├── Scripts          one folder per layer
│       │   ├── Settings         input, rendering
│       │   └── Tests            EditMode and PlayMode
│       ├── Plugins              what Unity copies into every project with text
│       └── WebGLTemplates       the page around the game in a browser
├── training                     the Python project of the study
│   ├── configs                  the plan of the study, the settings of the trainer
│   ├── reports                  the results, and the figures made from them
│   ├── src/practice_study       plan, practice, tests, statistics, report
│   └── tests
├── DESIGN.md                    the look of the game
└── THIRD_PARTY_NOTICES.md       the work of others and its terms
```

The game follows the [guide of Unity](https://unity.com/how-to/organizing-your-project): own files apart from the files of
others, first the kind and then the purpose, no spaces in names. The study follows the
[src layout](https://packaging.python.org/en/latest/discussions/src-layout-vs-flat-layout/).
[A test](game/Assets/_JumpSchool/Tests/EditMode/FolderRulesTests.cs) keeps it that way.

### The look

![The menu: the name of the game over a level, three wooden signs and the six pupils on the ground](docs/images/menu.png)

The interface is a level. There is ground to stand on, there are wooden signs to read and blocks to count. A chosen sign
rises as if somebody had jumped against it from below. On the report card, every pupil stands on a tower of the levels it
has won. There are no panels and no windows, because a level has none.

[DESIGN.md](DESIGN.md) holds the colours, letters, spaces and the rules behind them. All pages are Canvas prefabs made of
a few parts that repeat, and all texts come from string tables in English and Spanish.

### Tests

More than 100 tests check the game and about 30 check the study. Some guard what this page says:

- Jumps that the level search believes in are played with real physics, so that it does not promise a way that is none.
- The test levels are never practice levels.
- Every number of the results is the number in the result files, and the game shows the same ones.
- The networks in the game are the networks of the study, byte for byte.
- One test walks through all pages in both languages and measures whether every word has room.

Compiler warnings count as errors in the code of this project.

### Tools, and why

| Tool | What it is good for here |
| :--- | :--- |
| Unity 6.3 LTS with URP 2D | An engine with long support, 2D physics and tiles |
| [ML-Agents](https://github.com/Unity-Technologies/ml-agents) | Connects the game with the trainer. PPO is ready-made, so the study can be about practice |
| Inference Engine | Runs the trained networks inside the game. Nothing else has to be installed |
| Input System, Localization, Cinemachine | Keyboard and gamepad, texts in two languages, the camera |
| [PrimeTween](https://github.com/KyryloKuzyk/PrimeTween) | The movements of the pages |
| [Hierarchy Decorator](https://github.com/WooshiiDev/HierarchyDecorator) | Headings that keep the scenes in order |
| [rliable](https://github.com/google-research/rliable) | The statistics that reinforcement learning needs |
| [uv](https://docs.astral.sh/uv/), Ruff, pytest | One locked Python environment, one style, tests |

## Build it yourself

### The game

1. Install Unity **6000.3.31f1** and [Git](https://git-scm.com). Unity needs Git to fetch one of the packages.
2. Open the folder `game` in the Unity Hub, then the scene `Assets/_JumpSchool/Scenes/MainMenu.unity`, and press Play.
3. Tests are under **Window › General › Test Runner**, the build under **File › Build Profiles**.

A new level is **File › New Scene › RL Level**. Paint it, save it as `Scenes/Levels/Level_07` and add it to the build. The
menu finds it.

### The study

You need [uv](https://docs.astral.sh/uv/). A graphics card is not used. On a laptop with 16 cores, all 60 runs take about
half a day.

```powershell
cd training
uv sync
uv run pytest
```

| Command | What it does |
| :--- | :--- |
| `uv run study build training` | Builds the game that the pupils practise in |
| `uv run study start` | Works through all runs that have no result yet. It can be stopped and continued at any time |
| `uv run study progress` | Opens a page that shows how far the study is and explains its logs in plain words |
| `uv run study stop` | Saves everything and stops |
| `uv run study reference` | Lets the bot with fixed rules play the same tests |
| `uv run study report` | Calculates the results and writes the figures and the tables of this page |
| `uv run study publish` | Puts the trained networks and their results into the game |

Runs and builds are large. They go to `training/data`, or to the folder that is named in the file
`training/data_folder.txt` or in the variable `RLPLATFORM_DATA`.

## Credits and licences

The code, the interface and the trained networks are under the [MIT licence](LICENSE). The work of others is listed with
its terms in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and on the credits page of the game. The most visible parts
are the tiles and characters of [Kenney](https://kenney.nl), the music of Juhani Junkala and Zane Little Music, the letters
of The Soft Type Project, and the jump, which started as Tarodev's
[Ultimate 2D Controller](https://github.com/Matthew-J-Spencer/Ultimate-2D-Controller).

The study stands on these ideas:

- **Many levels make a player.** K. Cobbe, C. Hesse, J. Hilton and J. Schulman, *Leveraging Procedural Generation to
  Benchmark Reinforcement Learning*, ICML 2020.
- **Levels that are won sometimes.** A. Rutherford et al., *No Regrets: Investigating and Improving Regret Approximations
  for Curriculum Discovery*, NeurIPS 2024.
- **An opponent that builds levels.** M. Dennis et al., *Emergent Complexity and Zero-shot Transfer via Unsupervised
  Environment Design*, NeurIPS 2020.
- **How to compare a few runs.** R. Agarwal et al., *Deep Reinforcement Learning at the Edge of the Statistical Precipice*,
  NeurIPS 2021.
- **PPO.** J. Schulman et al., *Proximal Policy Optimization Algorithms*, 2017.
