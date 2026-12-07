# MoeChess

> **Status: In Development**
> MoeChess is actively in development. Systems, balance, visuals, and networking are still evolving and subject to change.

**MoeChess** is a 3D auto-chess (autobattler) built with **Godot 4.7 (.NET)** and **C# (.NET 8)**. Draft units from a shared shop, build Origin and Trait synergies, equip items, position your squad on a hex battlefield, and watch deterministic auto-battles play out across themed 3D arena boards.

---

## Features

- **Hex-Grid Auto-Combat**: Deterministic tick-based combat simulation with hex reservation, A* pathfinding, target prioritization, projectiles, volleys, status effects, and overtime phases.
- **Modular Unit & Ability Framework**: Extensible champion and ability architecture with auto-discovered unit definitions, custom triggers, animation mappings, and 3-of-a-kind star-level upgrades.
- **Data-Driven Synergy System**: Multi-tier Origin and Trait synergy framework with dynamic stat/effect bonuses and live UI tracking.
- **Shop, Economy & Bench Management**: Unit shop with rerolls, upgrade indicators, XP leveling, gold interest tracking, and drag-and-drop board/bench positioning.
- **Stage Rounds & Item Equipment**: Stage-based match loop with neutral PvE waves, PvP rounds, loot drops, item inventory management, and equippable stat/effect items.
- **Multiplayer & Board Scouting**: ENet host/client networking with synchronized board states and multi-board scouting.
- **Playable Avatars & 3D Arena Boards**: Walkable player avatar system and support for customizable 3D diorama arena boards with auto-discovery.
- **Stylized Visuals & Performance Controls**: Custom readability shaders (rim lighting, silhouette outlines, blob shadows, ground contrast), extensible 3D VFX routing, graphics settings menu, and an in-game performance overlay.

---

## Tech Stack

- **Engine**: Godot 4.7+ (.NET / Mono)
- **Language**: C# (.NET 8) & GDScript
- **Renderer**: Forward+ (Jolt Physics 3D)

### Running Locally

1. Install **Godot 4.7+ (.NET edition)** and the **.NET 8 SDK**.
2. Import placeholder or your own licensed models, icons, and VFX assets following the **Adding Your Own Assets** section below.
3. Open `project.godot` in Godot, or build the C# project via:
   ```bash
   dotnet build MoeChess.csproj
   ```
4. Run the main scene (`scenes/arena.tscn`).

---

## Adding Your Own Assets

Because third-party and copyrighted raw assets are excluded from this repository via `.gitignore`, you need to import your own models, icons, and VFX into the project before running it in Godot.

### Expected Directory Structure

Create these folders inside the project root and drop your imported assets into them (Godot will import them automatically when the editor opens):

```text
assets/
  characters/<unit_or_avatar>/   # 3D models (.glb) and textures
  icons/                         # Unit portrait icons (.png / .jpg / .webp)
  effects/<category>/            # 3D VFX scenes (.tscn), e.g. aura/, beam/, hit/, projectile/, slash/
scenes/
  units/                         # Unit wrapper scenes (unit_<name>.tscn)
  boards/<board_name>/           # Custom 3D boards (<board_name>.tscn)
```

### 1. Adding or Replacing a Champion Unit

1. **Import assets**: Place your 3D model at `assets/characters/<your_unit>/<your_unit>.glb` and its portrait icon at `assets/icons/<your_unit>.png`.
2. **Create or update the unit scene** (`scenes/units/unit_<your_unit>.tscn`):
   - Use a `CharacterBody3D` root with your unit C# script attached.
   - Add a `CollisionShape3D` child and a `VisualModel` (`Node3D`) child, then instance your `.glb` model inside `VisualModel`:
   ```ini
   [ext_resource type="Script" path="res://scripts/Units/MyHero/MyHeroUnit.cs" id="1_script"]
   [ext_resource type="PackedScene" path="res://assets/characters/my_hero/my_hero.glb" id="2_model"]

   [node name="MyHero" type="CharacterBody3D"]
   collision_layer = 4
   collision_mask = 5
   script = ExtResource("1_script")

   [node name="VisualModel" type="Node3D" parent="."]

   [node name="Model" parent="VisualModel" instance=ExtResource("2_model")]
   ```
   *(To replace an existing unit's model instead, open its existing `.tscn` under `scenes/units/` and point the `.glb` external resource to your placeholder or custom model.)*
3. **Wire the unit in C#** (`scripts/Units/<YourUnit>/<YourUnit>Unit.cs`):
   - Subclass `ChampionUnit` for unit behavior and `UnitDefinition` for stats/paths/animations.
   - `UnitRegistry` (`scripts/Data/UnitData.cs`) automatically discovers every concrete `UnitDefinition` subclass at startup—no manual table edit required.
   ```csharp
   using Godot;

   public partial class MyHeroUnit : ChampionUnit
   {
       protected override void InitializeUnit()
       {
           UnitName = "MyHero";
           IconPath = "res://assets/icons/my_hero.png";
           base.InitializeUnit();
       }
   }

   public class MyHeroDefinition : UnitDefinition
   {
       public MyHeroDefinition()
       {
           Id = 100;
           Name = "MyHero";
           ScenePath = "res://scenes/units/unit_my_hero.tscn";
           IconPath = "res://assets/icons/my_hero.png";
           Role = "Fighter";
           Cost = 1;
           ModelScale = 1.0f;
           attack_type = "melee";
           range = 1;
           sfx_projectile = "my_projectile"; // Optional for ranged units

           Animations = new UnitAnimations
           {
               Stand = "Idle",
               Walk = "Walk",
               Attacks = new[] { "Attack" },
               Cast = "Cast",
               Death = "Death"
           };

           SetStar(1, manaMax: 60, manaStart: 20, aspeed: 0.7f);
           SetStar(2, manaMax: 60, manaStart: 20, aspeed: 0.7f);
           SetStar(3, manaMax: 60, manaStart: 20, aspeed: 0.7f);
       }
   }
   ```

### 2. Adding or Replacing a Player Avatar

1. **Import the model**: Place your `.glb` under `assets/characters/player_<name>/<name>.glb`.
2. **Create or update the avatar scene** (`scenes/player_<name>.tscn`): Attach `res://scripts/Players/player.gd` to a `CharacterBody3D` root and instance your `.glb` under a `VisualModel` (`Node3D`) node.
3. **Register in `scripts/Players/PlayerAvatarRegistry.cs`**: Update an existing entry in `_avatars` or register a new one:
   ```csharp
   PlayerAvatarRegistry.Register(new PlayerAvatarDefinition
   {
       Name = "MyAvatar",
       ScenePath = "res://scenes/player_my_avatar.tscn",
       ModelScale = 1.0f,
       Animations = new PlayerAnimations
       {
           Stand = "Idle",
           Walk = "Walk",
           UnitHold = "Hold",
           UnitDrop = "Drop",
           Win = "Victory"
       }
   });
   ```

### 3. Adding Custom VFX / Combat Effects

1. **Import VFX scenes**: Place `.tscn` effect scenes in any subfolder under `assets/effects/` (for example `assets/effects/projectile/my_bolt.tscn` or `assets/effects/impact/my_hit.tscn`) or under `scenes/effects/`.
2. **Use in code**: `SFX` (`scripts/Effects/SFX.cs`) automatically discovers `.tscn` files in `res://assets/effects/` and `res://scenes/effects/` by filename (without `.tscn`), or accepts a full `res://...tscn` path:
   ```csharp
   // Play a one-shot aura/impact effect on a unit
   SFX.PlayOnUnit(caster, "my_hit", "chest", 1.0f);

   // Launch a homing projectile from caster to target
   SFX.FireProjectile(caster, target, "my_bolt", new SfxOptions
   {
       Speed = 18.0f,
       Scale = Vector3.One
   });
   ```

### 4. Adding Custom Arena Boards

Place your board scene at `scenes/boards/<board_name>/<board_name>.tscn`. `BoardRegistry` (`scripts/Players/BoardRegistry.cs`) automatically discovers any board folder under `res://scenes/boards/`.

---

## Credits

This project was developed locally using public and free community VFX packs, shader resources, and Godot plugins:

- **Binbun3D** — Stylized 3D fire and VFX emitters/shaders
- **REEBOO Labs** — Stylized VFX sample packs (VFX, Beams, Combat, Portals, Projectiles)
- **Kenney** — Kenney Particle Pack (CC0)
- **Inkharbor Studio** — Ember VFX 3D Lite
- **heyheythere** — Magic Circles 3D & Storm & Wind 3D
- **EDGEFLUX FX** — Stylized 3D slash, hit, and weapon trail VFX
- **Berry VFX** — Shared VFX meshes and shaders
- **Drwalin** — Procedural noise textures and shader utilities
- **Brackeys** — Brackeys' Particle Controls (Godot editor plugin)

All third-party assets remain the property of their respective creators and are governed by their original licenses.

---

## Disclaimer

- **Copyrighted Materials & Non-Profit Personal Project**: During local development, this project uses copyrighted materials (such as anime and game characters, models, icons, and third-party VFX). MoeChess is strictly a **non-profit, personal project** built for learning and experimentation. No copyright infringement is intended; all trademarks, character likenesses, and third-party assets belong to their respective owners.
- **No Third-Party Assets Distributed (Replacements Required)**: All third-party and copyrighted raw assets (3D models, icons, VFX packs, effects, and third-party plugins) are excluded from this public repository via `.gitignore`. Anyone cloning this repository **must replace those missing assets with placeholders or their own / properly licensed models and effects** (see **Adding Your Own Assets** above).
- **Development Approach**: This project is developed using a **mix of manual coding and AI-assisted coding**.
- **Work in Progress**: MoeChess is actively in development; features, code structure, and content are subject to change.

---

## License

Original source code in this repository is licensed under the [MIT License](LICENSE). Third-party assets and copyrighted materials are excluded and remain subject to their respective owners' terms.
