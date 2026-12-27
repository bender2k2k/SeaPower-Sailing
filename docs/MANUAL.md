# Sailing (Sail plugin 0.5.15) for Sea Power

Source code: https://github.com/bender2k2k/SeaPower-Sailing

Sailing ships that sail. The plugin works the canvas, the crew and the helm of any ship that carries a `[Sail]`
profile: it sets or furls sails for the ordered speed and the wind, braces the yards, heels the ship, limits her
speed to what the canvas gives, tacks or wears on its own when the order points into the wind, tears sails and
carries away masts in squalls or under fire, and in a rare white squall can capsize a tender ship.

This mod contains **no ships**. Ships are separate mods that need this one: *Amerigo Vespucci*, the ships of the line and frigates of *Hearts of Oak*, and the packs *Hearts of Oak - Small Ships* and *Hearts of Oak - War of 1812* (which also need *Broadside* to fight).

## Install
1. Subscribe to **Keel** (run `KeelSetup.exe` once from its folder; **Anchor Chain**, installed by hand, works too) and to this mod.
2. In the Mods menu enable this mod **below Keel**, then fully restart the game.
3. Subscribe to a sailing-ship mod and enable it too.

Settings: `BepInEx\config\com.silvio.seapower.sail.cfg`. Log: `BepInEx\Sail.log`.

## Playing
- Order speed and course as usual. Telegraph positions are speeds from the ship's profile; the last one is "all the
  canvas that makes sense". With a set speed she carries just enough sail for it.
- An order into the wind makes her beat close-hauled and go about every `TackLegMinutes`.
- The helmsman steers by the wind as the officer of the watch reads it, averaged over a couple of minutes
  (`HelmLagSeconds`): passing shifts heel her and change her speed but do not swing her head round. When the wind
  changes, a sail is set or furled only if the need lasts `PatienceSeconds`; speed orders, menu orders and striking
  canvas in a gust act at once.
- The whole crew works all the canvas at once: from bare poles to all sail set in `SetSeconds` (45 s), all sail in
  in `FurlSeconds` (30 s) with a trained crew; green crews and heavy losses are slower.
- Right-click menu (under **Ship > Sail**): sailing status, auxiliary engine on/off (if she has one), "Furl all sails" / "Make sail" (to go under engine alone, or to lie stopped), and on ships with figures on the yards "Man the yards" / "Lay down from aloft" (the sails come in first).
- The battle map shows a wind arrow beside each of your sailing ships, with its speed (gusts in brackets).

### Wind and weather
The game's wind is steady and depends on the sea state only. The plugin adds gusts, shifts and squalls, and the sky
sets how much: under a clear sky the wind is steady (gusts about 5 %, shifts about 1.5°, a squall every three hours);
overcast with rain it is gusty and shifty (gusts about 13 %, shifts about 7°, three squalls an hour); in a
thunderstorm squalls come often and hard, and white squalls are many times more likely. The same on every client.

### Damage
Hits near a mast hole its sails, tear them, and can bring the mast down; fires in the rig burn canvas. A mast carried
away leaves wreckage alongside for 5–10 minutes that slows her and drags her head round. Flooding reduces her
stability; a badly holed ship sets no more canvas. A white squall can capsize her (with Sinking Variety, she capsizes
visibly).

## For ship modders
A ship becomes a sailing ship when its unit ini has a `[Sail]` section (or a file
`BepInEx\config\Sail\<objectIniName>.ini` exists, to try the plugin on an existing ship).

```ini
[Sail]
Displacement=4146          // t
LWL=69.1                   // m
Beam=15.56
Draft=7.49
GM=1.51                    // m
AVS=105                    // angle of vanishing stability, deg
GZ=5:0.134,10:0.271,...    // righting-arm curve, deg:m
DownfloodDeg=40
HeelLimitDeg=15            // she shortens sail above this
CloseHauledDeg=65          // closest angle to the true wind
EnginePowerKW=1491         // 0 = no engine
EngineMaxKnots=12
EngineDefault=Off
TelegraphKnots=0,3,6,9,12,99
// name | m2 | centre of effort above WL (m) | square/foreaft | order | max wind kn | (unused, keep a number) | m2 per mast | object prefix
Group1=courses | 434 | 26.3 | square | 1 | 70 | 240 | fore:166,main:187,mizzen:81 | Sail_Courses
// optional, for battle damage
MastPositions=fore:19.66:50,main:-2.24:54,mizzen:-26.64:43   // mast : metres forward of origin : top above WL
MastStrength=8
DeckHeight=4.3
WreckSide=fore:1,main:-1,mizzen:1                           // 1 = wreck model on starboard
```

### Model objects the plugin drives
Names are matched anywhere in the unit's hierarchy (after `_` or at the start), so they can be submodels.

| Object name | Behaviour |
|---|---|
| `<prefix>_set_<mast>[_n]` | the set sail; scaled from the yard as it is set, shown when set |
| `<prefix>_furled_<mast>[_n]` | the furled sail; shown when not set |
| `Yard_<mast>_<n>` | braced round to the wind (about the vertical axis); n ≥ 2 hidden when the mast is lost |
| `Boom_<mast>` | spanker boom and gaff: swung to leeward |
| `..._swing` | a fore-and-aft sail that swings with the boom |
| `MastTop_<mast>`, `RigTop_<mast>` | upper mast and its rigging, hidden when the mast is carried away |
| `Wreck_<mast>` | wreckage alongside, shown while it drags |
| `<prefix>_crew_<mast>` | topmen on that sail's yard, shown while it is set or furled (turned with the yards for square sails) |
| `Crew_yards_<mast>` | hands manning the yards, shown on the menu order once all canvas is in; origin on the mast axis |
| `Crew_helm` | helmsmen |
| `Wheel_spin` | the wheel, turned with the rudder about its fore-and-aft axis; origin on the axle |
| `Crew_watch_<k>` | the watch on deck, k = 1..3: sets 3 and 2 disappear as the ship takes damage |
| `Crew_braces_<k>` | hands at the braces, k = 1..2, shown while tacking, wearing or working sail |

Crew figures are drawn only when the ship is at least `[Crew] MinShipPixels` (300) pixels long on screen, and never
while she sinks or after she capsizes.

Square sails belly forward and turn with the yards; fore-and-aft sails are mirrored so they always belly to leeward.
Model sails with the origin on the mast axis at the yard (square) or at the tack (fore-and-aft).
Mast names are free text but must be the same in the profile and the object names.

### New in 0.4.1: hull, leeway, helm, crew and damage control

Optional profile keys (`[Sail]`):

| Key | Meaning | Default |
|---|---|---|
| `Complement` | men on board | a quarter of the displacement in tons |
| `WettedArea` | m² of wetted hull: with no engine to calibrate the hull, its resistance comes from its lines | — |
| `Prismatic` | prismatic coefficient Cp: a full hull meets its wave wall earlier (Fn0 = 0.40 − 0.6 (Cp − 0.55)) | — |
| `HullRoughness` | added friction coefficient (a weedy bottom ~0.0008) | 0.0004 |
| `FormFactor` | 1 + k of the hull | 1.3 |
| `LateralArea` | m² of hull resisting leeway | 0.85 × LWL × draught |
| `HullLift` | lift per radian of leeway (18th-century hull ~0.45, modern keel ~0.8) | 0.6 |
| `Windage` | m² of hull and top hamper side-on | 6 × LWL |
| `TurningCircle` | turning circle in ship lengths: her greatest rate of turn is 2/TurningCircle × speed / LWL | 4.5 |

- **Leeway**: the side force of her sails and the wind on her hull is balanced by the hull's lateral resistance. She slides to leeward: a few degrees running free, more close-hauled, and she drifts when stopped.
- **Helm**: under sail her rate of turn is capped by her length and speed. Luffing up is a little easier than bearing away. Tacking and wearing come quicker with the hands at the braces; a green or depleted crew is slower. Under engine the game's turning is left alone.
- **In irons**: a ship stopped head to wind backs her headsails and pays off on her own.
- **Crew**: casualties (`CrewHit`, used by Broadside) slow sail handling.

Systems the plugin reads (by `SystemName`):
- **`…Mast_<mast>`** (e.g. `MYSHIP_Mast_fore`, any system type): that mast in the damage control window.
  - Destroyed by the game, the mast goes by the board.
  - Carried away by the plugin, the system is destroyed and stays so.
- **`…Crew`**: shows "Crew 380/400" in the damage control window, with its bar at the men fit for duty.
- **Power system on a ship with no engine** (`EnginePowerKW=0`): her running rigging. Its damage slows her (×0.9 light … ×0.3 destroyed).

### New in 0.4.2: wave resistance by weight

Only for ships whose hull comes from the lines (`WettedArea`, `Prismatic`):

- The displacement/length ratio, DL = tons / (LWL/10)³, now sets the wave wall.
- **A heavy hull meets the wave wall sooner:** Fn0 = 0.40 − 0.6 (Cp − 0.55) − 0.008 (DL − 16).
- **She also meets it harder:** `WaveK` = 3 (DL/16)^1.5.
- **Effect:** a frigate (DL 16) now outsails a 74 (DL 20) by about a knot in a fresh breeze (11.5 against 10.4 kn on
  the beam in 24 kn of wind), and by a little less in light airs.

### The lee of other ships
A ship with sail set casts a cone of weaker wind to leeward.

- **How much she steals:** a ship sailing in that cone loses up to `WindShadowMax` (55 %) of the wind. The loss is in
  proportion to the canvas set just to windward of her.
- **How far it reaches:** the cone fades out at 10 mast heights downwind and at its edges (0.6 H + 0.15 × distance each
  side). Several ships' shadows combine.
- **Messages:** "In the lee of…" and "Clear of…".

### New in 0.5.0: studding sails, anchors, grounding, boats and towing

**Sail group conditions.** A tenth field in a `GroupN=` line makes a group conditional (comma-separated):

| Condition | Meaning |
|---|---|
| `flank` | set only at the last telegraph position (all the canvas that makes sense) |
| `tws<=K` | only in a true wind of K knots or less (struck at once above it, with a 2-knot margin to set it again) |
| `twa>=D` | only with the true wind D degrees or more off the bow |
| `sided` | parts named `..._port_...` / `..._stbd_...` are set only on the weather side when reaching (both when running) |

Example (Hearts of Oak): `Group8=studding sails | 644 | 23.3 | square | 8 | 22 | 300 | fore:402,main:222 | Sail_Studding | flank, tws<=16, twa>=80, sided`.
Studding sails also come in by themselves when an enemy is within `ApproachRangeM` (Broadside).

**Ground tackle and boats** (optional profile keys):

| Key | Meaning | Default |
|---|---|---|
| `Anchors` | bower anchors | 2 (1 under 300 t) |
| `CableM` | cable length (m): she can anchor in up to a third of it | 200 (150 under 500 t) |
| `AnchorHoldKn` | true wind at which an anchor starts to drag | 40 |
| `WeighSec` | time to weigh an anchor with a full crew | 90 |
| `SpringSec` | time to get a spring on the cable | 240 |
| `GroundPoundPower` | damage of each blow when aground in a sea | 1.6 |
| `Boat1` … `Boat12` | her boats, one line each (0.5.15, see below) | none: she has no boats |
| `BoatLowerSec` | time to hoist out her boats | 300 |

Model objects: `Anchor_stowed_<n>` (shown at the cathead while the anchor is not down) and `Anchor_cable_<n>` (shown
while it is down).

**Missions.** `Anchored=True` in a unit's section starts her at anchor.

**Running aground.** Soundings at the bow and amidships against 0.95 × her draught; aground, she stops and pounds every
15 s in a sea. Her boats can kedge her off toward the deepest water.

**Towing.** From the menu of the ship to be towed ("Take her in tow by …"), the tug within 400 m, both nearly stopped.
The hawser takes 10–20 minutes to pass; then the tow is held 200 m astern of the tug. The tug's speed falls with the
tow's resistance and her rate of turn by 45 %; heavy seas and sharp turns can part the hawser.
The AI tows ships of its side that have lost two masts or most of their men, and stands toward them (up to 6 km) to do
it, only with no enemy within 4 km; it casts off if one comes within 2.5 km.

New members for other plugins: `ClearForAction` (strike studding sails), `Anchored`, `SetSpring(deg, quiet)`,
`TowBusy` (towing or standing toward a ship to tow), `Losses`.

### New in 0.5.4: assists, tacking and wearing, waypoints
- **Assists** (config section `[Assists]`, and the right-click menu **Ship > Assists**, per ship):
  - `PlayerBeatAssist` (default false): the officers beat to windward for you. Off: an order inside the dead angle makes her lie close-hauled on that tack; you beat with a zig-zag of waypoints.
  - `PlayerTackWearAssist` (default false): the officers choose between tacking and wearing. Off: she tacks when her bow goes through the wind, wears when her stern does.
  - `AiSailAssist` (default true): the AI ships use both.
  - "Spring by the officers" (at anchor) is in the same menu; Broadside adds its helm in action and collision avoidance there.
- **Ship > Sail > Tack now / Wear now**: onto the other tack at once, at the same angle from the wind; she holds it until the next order.
- A manoeuvre once begun is finished; its target is kept relative to the wind, so a shift does not restart it. After it, 90 s before the officers change their mind.
- Tacking is easier: quicker turn in stays, headsails aback swing the bow; missed stays only below 0.6 kn after 30 s.
- Waypoint tolerance = 0.6 x turning circle x length, 120-450 m.
- Boats: none in the water at the start; the AI hoists them out after 2 minutes of calm (< 3 kn) and recalls them after 30 s of breeze (> 5 kn). Kedging off: the kedge goes toward the deep water at the longest range (250-45 m) where it holds.

### New in 0.5.15: her own boats

The boats that tow and kedge are the ones on her deck or in her davits. They leave their places one after the other when they are hoisted out (those that lie in another boat first), row with their own oars and men, and go back when they are hoisted in. A boat shot to pieces is gone. **A ship that lists no boats cannot be towed by boats nor kedge.** The old keys `Boats`, `BoatOars` and `BoatLenM` are no longer read.

One line for each boat in `[Sail]`; lengths in metres, heights above the boat's keel:

`Boat1=<submodel> | length | beam | depth | draught afloat | lies in boat n (0: no) | oars or motor | height of the stern bench | height of the transom | x:y:z of each thole, ...`

(x to starboard, y forward of amidships, z up). Each thole is one oar and one man, and a coxswain comes with them; a motor boat has no tholes, a crew of three, and pulls about as much as sixty oars.

Submodels of the ship (all of them ordinary meshes of her OBJ):

| Name | What it is |
|---|---|
| `Boat_<n>` | the boat in her place aboard. Origin amidships on the keel, bow along +Z |
| `Boat_gear_<n>` | what lies in her there: oars, mast, breakers (optional) |
| `Boat_chocks` | what stays on the deck when the boats are away (optional) |
| `Boatman_0` … `Boatman_7` | one oarsman of the starboard side at eight instants of the stroke, seated at the origin and looking along +Z; same mesh, same order of the vertices |
| `Boatman_8` | the same man resting on his oar |
| `Boatman_cox` | the coxswain, looking forward |
| `Boat_oar` | an oar: thole at the origin, loom along -X, blade along +X, the outboard part 1 m long (the plugin stretches it) |
| `Boat_rudder` | rudder and tiller for a boat 1 m deep; origin at the top of the transom |

The men, the oar and the rudder are patterns that the plugin copies: put them inside the hull, where nobody sees them without the plugin. The picture of the men holds four tiles side by side: three oarsmen (the mesh uses the first) and the coxswain.

### New in 0.5.14: colours in the wind

- The flag streams down the apparent wind, whatever her course: aft when close-hauled, over the lee side with the wind abeam, forward when she runs. In a calm it hangs along the staff; as it freshens it lifts and ripples faster.
- It works on every sailing ship with a submodel called `Flag1` (or `flag...`), with no change to the model: the hoist is found from the mesh. A flag hoisted at the peak of a gaff (a submodel whose name contains `gaff`) swings with the gaff and goes with the mizzen.

### New in 0.5.13: relief and fine textures

- Ships whose folder holds a `..._relief.png` get true relief on planks, ropes and canvas, and smaller copies of the textures for the distance (config: `Performance / FineTextures`).

### New in 0.5.12: galleys
For ships that also carry the Galleys plugin (*Classical Trireme*): `Galley=True` in the `[Sail]` profile.
- The oars are the "engine": `EngineOn` = oars out. Their speed comes from the rowers (`OarKn`: crew, fatigue, broken oars), and with a fair wind the sails add to it.
- The masts can be lowered (`RigDown`): then no canvas can be set, the wind does not heel her and shot does not find the rig.
- Everything else is as for the other sailing ships: gusts and squalls, leeway, heel, braced yards, torn sails, lost masts.

### New in 0.5.11: for fireships
- `SailShip.CrewExempt`: no crew penalty on her handling (a fireship's skeleton crew still sails her).
- `SailShip.ForceFlank`: all plain sail whatever the ordered speed.
- `SailShip.CrewAway`: her people have left her; the crew figures are hidden until it is cleared.
- The equilibrium speed on any heading in the present wind, for Broadside's fireship curves.

### New in 0.5.10: sink guard against shot holes
- The game's check in `Compartments` sinks a ship pitching past 8 degrees with any compartment flooded beyond minor:
  two or three balls at the waterline in the bow did it (the Confiance went down at 4.5 % flooding, 97 % integrity).
  For a sailing ship the pitch case is now refused until the total flooding reaches `[Physics] SinkGuardPitchFlood`
  (30 %) or her integrity falls under 25 %; the roll case (past 70 degrees) keeps the 0.5.8 rule. The game's own
  40 % flooding, Sail's capsize, the magazine and Sinking Variety still sink her.
- `[Sail] SideInches=` (optional): thickness of her side at the gun deck, inches; Broadside estimates it from the
  displacement when it is missing.

### New in 0.5.9: tacking
- After missing stays and paying off on the new board she keeps it (before, the rule that keeps the old board for two
  minutes after a missed tack sent her straight back across the wind at half a knot, round and round).
- `[Steering] MinTackKnots` (2.5): she goes about only with this much way on her; below it she stands on close-hauled
  to gather way first ("Not enough way on her to go about: gathering way first").

### New in 0.5.8: speed by the forces, sink guard, missions at anchor
- **Speed by the forces** (0.5.6, config `[Speed] Inertia`): under sail her speed is integrated every frame from the
  thrust of the canvas at her present speed (backed sails -30 % when head to wind, times `RigFactor`) against the hull's
  drag (`+60 %` with the rudder hard over, doubled with wreckage alongside), over her mass plus 10 % entrained water.
  The speed is written just before the game moves her (prefix on `Vessel.applyMainThrust`), so the game's own
  acceleration and braking no longer act: the order decides how much canvas to set, the canvas decides the speed.
  Not under engine or sweeps, at anchor, aground, towing or towed, kedging, or after a collision (> 0.4 kn change by
  something else: the physics restarts from the game's value). `Inertia` 1 = as computed, 2 = twice the mass, 0 = off.
- **Sink guard** (0.5.8, config `[Physics] SinkGuard`, default true): the game sinks a ship from `Compartments` when she
  pitches past 8 degrees with a compartment flooded beyond minor, or rolls past 70 degrees; under time compression the
  buoyancy springs can kick a sound hull past that for one frame. For a sailing ship with integrity >= 90 %, flooding
  < 5 % and not capsized by Sail, the call is refused, the hull set upright and its angular velocity cleared (log
  `SinkGuard:`). After 20 s of repeated calls she is let go.
- **Anchored=True** (0.5.7): if the chart is still loading or the depth is beyond a third of her cable, she waits up to
  20 s for a bottom; then the mission's anchor stands anyway, on all her cable.
- **Dead run** (0.5.5): with her head and the order both more than 170 degrees off the wind, a change of side is a
  touch of the helm, not a wear.

### For other plugins (by reflection)
`Sail.Runner.Ships` is a static dictionary from vessel to her `Sail.SailShip`. Broadside and Boarding Parties use these
members of `SailShip`:

| Member | What it is |
|---|---|
| `SailsFurled` | All sail is furled. |
| `HelmWindFrom` | The wind as her officer of the watch reads it. |
| `CapKn` | The speed her canvas can give her now. |
| `P.CloseHauledDeg` | The closest angle she will sail. |
| `Hands` | Fraction of her men fit for duty. |
| `Alive` | Men fit for duty. |
| `MastsLost` | Masts carried away. |
| `TakeHit(world, power, he, fuel, radiusM, what)` | Damage to the rig. |
| `CrewHit(men, what)` | Casualties. |
| `SetPrizeCrew(men, why)` | Puts a prize crew aboard. Under a fifth of her complement she furls her sails. |
| `Detach(men)` / `Rejoin(men)` | Men leaving the ship (boarders) and coming back. |
