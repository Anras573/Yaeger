# Wargame Tutor

Status: the shooting rules engine (`WargameTutor.Rules`), the pack loader (`WargameTutor.Content`), the
lesson runner (`WargameTutor.Lessons`), the web client (`WargameTutor.Web`) and the first pack with lesson
one (`Packs/training`) are implemented under `Apps/WargameTutor`, with tests under `tests/`. Lesson one has
not yet been tried with a newcomer, and opening local packs in the web client is not built. Working title.

## Problem

Tabletop wargames are hard to learn from a rulebook. The rules are long, and a new player cannot
easily see why a given dice result succeeded or failed. We want short interactive lessons, played
with virtual models on a virtual battlefield, that teach the concepts behind Warhammer 40,000.

The project has three goals, in priority order:

1. A public teaching tool that anyone can open in a browser.
2. A tool that can load other content packs from a local folder.
3. A showcase for Yaeger.

### Success criterion

Someone new to the game finishes the second, unaided attack in lesson one without hints, and can
explain why the tougher target was harder to hurt. If the lesson is no clearer than reading the
rules, stop or rethink before building more.

## Approach

A standalone rules engine, data-driven content packs, and a 2D top-down browser client on Yaeger.

Alternatives considered:

- **Tabletop Simulator mod.** Provides multiplayer and a shared table, but has no knowledge of the
  rules, requires every learner to buy it, and similar mods have reportedly been taken down.
- **3D desktop client first.** A better showcase, but testers must download it, and camera and model
  work would come before we know whether the lesson teaches well. Yaeger's 3D rendering is currently
  native-only.

Starting in 2D means the board view is redone if we move to 3D. The rules, content and lessons are not.

### Content policy

The public pack uses original units and lesson text written in our own words. Nothing in this
repository, its releases or its screenshots may contain Games Workshop names, datasheets, rules text,
artwork or models, apart from a plain statement of which game the lessons help you learn. Packs loaded
from a local folder are never committed. This lowers the IP risk but does not remove it; review the
current Games Workshop guidelines before a public release, and get legal advice before charging money.

## Design

### Components

| Component | Responsibility | Depends on |
|---|---|---|
| `Rules` | Takes a game state and an action; returns a new state and a list of explained steps | Nothing (plain C#) |
| `Content` | Loads and validates packs of units, weapons and lessons | `Rules` |
| `Lessons` | Runs a lesson script: what to show, what the player may do, when to advance | `Rules`, `Content` |
| `Web` | Draws the board with Yaeger, and the explanation panel in HTML | All of the above, `Yaeger.Browser` |

`Web` displays results and never decides rules. The explanation panel is HTML beside the canvas because
Yaeger's panel and label rendering is native-only, and HTML provides wrapping, scrolling and tooltips.

### Data flow

1. `Content` loads a pack; `Lessons` builds the starting state from the lesson's setup.
2. The player acts in `Web`, which passes the action to `Lessons`.
3. `Lessons` checks that the current step allows the action, then calls `Rules`.
4. `Rules` returns the new state and structured steps.
5. `Lessons` turns the steps into text; `Web` updates the board and panel.

### Attack resolution

Dice are resolved in batches, not one attack at a time:

1. **Hit:** one D6 per attack. Succeeds on the weapon's skill or higher.
2. **Wound:** one D6 per hit, compared against strength and toughness:

   | Strength vs toughness | Needed |
   |---|---|
   | At least double | 2+ |
   | Greater | 3+ |
   | Equal | 4+ |
   | Less | 5+ |
   | Half or less | 6+ |

3. **Save:** one D6 per wound, all rolled together, then applied from lowest to highest. Each is
   allocated to an already wounded model if there is one. An invulnerable save uses the unmodified roll;
   otherwise armour penetration modifies the roll.
4. **Damage:** each failed save removes wounds equal to the weapon's damage. Damage beyond a model's
   remaining wounds does not carry over to another model.

An unmodified 1 always fails. An unmodified 6 to hit or wound always succeeds.

`ap` is stored as zero or a negative number and added to the save roll.

Source: the [official core rules](https://40k-rules.warhammer-community.com/en/core-rules), read in
December 2026. The parts we read do not state an edition, but the attack sequence matches a reference
that is explicitly for 11th edition. No rule carries leftover damage from one attack to another model.

Range is measured between the closest edges of the bases and checked for each model, so part of a unit
can fire while the rest cannot. When no model is wounded, the defender may choose which one takes the
next attack; for now the engine takes them in list order.

In the first version every model in a unit shares one profile and one set of weapons. The engine does
not yet track phases, turns or whether a unit has already fired.

### Content format

A pack is a folder holding a manifest, unit files and lesson files. Unit example:

```json
{
  "formatVersion": 1,
  "id": "militia",
  "name": "Colony Militia",
  "keywords": ["infantry"],
  "models": [{
    "count": 5, "baseMm": 32,
    "toughness": 3, "save": 5, "invulnerable": null, "wounds": 1,
    "weapons": ["rifle"]
  }],
  "weapons": [{
    "id": "rifle", "name": "Service rifle", "rangeInches": 24, "attacks": 2,
    "skill": 4, "strength": 4, "ap": 0, "damage": 1
  }]
}
```

The manifest is `pack.json`: `formatVersion`, `id`, `name`, and `units` and `lessons`, which list file
paths inside the pack. Version 1 allows exactly one entry in `models`. Unknown and duplicate fields are errors, so
typos are caught.

The loader takes a function that reads a file by relative path, because the browser has to fetch files.
Local packs belong in `Apps/WargameTutor/LocalPacks/`, which git ignores.

A lesson file holds the board size and a list of scenes. Each scene is one attack: its unit positions,
its dice, and an ordered list of steps:

| Step | Purpose |
|---|---|
| `explain` | Text to read |
| `choose` | The player picks a target, with wording for out of range and friendly units |
| `predict` | The player says what the `hit`, `wound` or `save` roll needs. With a `hint`, a first wrong answer can be corrected; without one, the answer is given at once |
| `roll` | Reveals the `hit`, `wound`, `save` or `damage` stage |

A scene without `dice` rolls randomly. Its `hit`, `wound` and `save` rolls then need `none` wording for
when nothing carries on, which ends the attack and skips to whatever follows the damage roll.

Wording can include values: `{range}`, or `{hits:shot|shots}` for "1 shot" or "3 shots". The loader plays
through every attack and refuses a lesson that has scripted dice left over or missing, more or fewer than
one legal target, or wording that uses a result before it is revealed.

`Rules` returns explanations as data (for example `WoundRoll`, needed 3, strength 4, toughness 3), not
sentences. Lesson wording can then change without touching the rules.

### Training pack

| Unit | Role | Shot at by the militia rifle |
|---|---|---|
| Colony Militia | The player's squad: 5 models, 2 attacks each, hitting on 4+ | - |
| Dust Raiders | Easy target: toughness 3, save 6+, 1 wound | Wounds on 3+ |
| Shellback Guard | Tougher target: toughness 5, save 4+, 2 wounds | Wounds on 5+ |

The tougher target is deliberately not extreme. All stages of the attack should usually still happen on
the random retry, so the learner sees each number change.

### Lesson one: your first shooting attack

The player has five infantry facing small enemy squads, seen from above.

1. **Pick a target.** Range is drawn on the board, with one enemy in range and one out of range. On the
   unaided attack it is drawn only after an answer, because it gives the answer away.
2. **Predict, then roll.** Before each roll the player answers "what do you need?", then sees why.
3. **Follow the dice.** Each stage shows which dice carried on, through to models being removed.
4. **Try again unaided** against a tougher target.

Dice are scripted the first time and random on the retry. The retry does not repeat the numbers in its
questions, so the web client must show the profiles of the player's weapon and the enemy units.

### Roadmap

1. `Rules` and a small original pack, enough for one shooting attack.
2. Lesson one in the browser, tested with a newcomer. **Continue only if it meets the success criterion.**
3. Further lessons: movement and coherency, cover and line of sight, charge and fight, objectives.
4. Showcase work: 3D, browser 3D, and a small skirmish against a simple AI.

An engine feature is added to Yaeger only when a lesson needs it. The game should eventually move to its
own repository so that Yaeger stays a general engine.

## Error Handling

- **Invalid pack:** refuse to load it, naming the file, field and problem.
- **Illegal action:** leave the state unchanged and return a structured reason, such as out of range with
  the distance and maximum. The lesson presents it as teaching feedback.
- **Scripted dice run out:** stop with an error. Never fall back to random dice.

## Testing

- **Rules:** xUnit tests for every strength/toughness band, unmodified 1s and 6s, armour versus
  invulnerable saves, save order, allocation and wasted damage.
- **Determinism:** the same seed and actions always give the same result.
- **Content:** every public pack loads, and every lesson can be played to the end automatically.
- **Browser:** one Playwright run through lesson one, with a mouse and by touch, plus a broken pack and a
  browser without WebGL. It is run by hand for now, not in CI.

### Hosting

Not published. Lesson one is tried with a newcomer from a local copy first, and the Games Workshop guidelines
have to be settled before any public release (see the content policy). The page uses relative addresses, so it can
later be hosted in any folder, such as one on the docs site.
- **Teaching:** a session with someone new to the game, judged against the success criterion.

## Out of Scope

For the first version: movement, cover, line of sight, special abilities, characters and attached units,
AI, multiplayer, army building, accounts, 3D, and mobile-specific layout.

## Open Questions

- Cover appears to worsen the attacker's hit roll. This came from a summary, so confirm it against the
  core rules before writing the cover lesson.
