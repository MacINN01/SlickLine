# Slickline — design direction

Client-supplied design doc, recorded 2026-07-26. **This is the target game, not the current
demo.** The demo built so far covers a subset; see `BACKLOG.md` for the gap between the two.

## Core fantasy

A team of hunters tracks down and kills a monster called a Slick before it becomes too powerful.
The Slick must eliminate each hunter while spreading oil to control the map and dominate key zones.

## Core loop

- **Early game** — Slick dominant, hunters vulnerable
- **Mid game** — Hunters carve safe paths and zones, activate beacons
- **Late game** — Hunters reclaim space, the Slick becomes hunted

## Win conditions

- **Hunters** — kill the Slick
- **Slick** — kill all hunters, or survive until the round ends

## Match rules

- Hunters have 1 life
- Critical damage puts a hunter into a **downed** state
- A downed hunter can be revived by a teammate **once per match**
- Beacons permanently burn ink in their radius

## Weapons

### Flamethrower
Beginner-friendly. Lets any skill level contribute by clearing paths, controlling space and
preventing oil spread.

- Parries oil spread
- Narrow, short range
- **Low** damage to the Slick
- Highly effective at destroying oil and denying areas
- Limited ammo tank
- Refilled at the truck or at oil burners

### Harpoon Gun
High-skill, sniper-like, for precision players.

- Bolt-action, 6 shots
- Long range, long reload
- **High** damage to the Slick
- Medium oil damage
- Pulls the Slick out of its oil

### Scatter Gun
Most effective close to mid range, where the spread does significant damage to the Slick.

- Semi-auto, 4 shots
- Short to mid range, medium reload
- Medium damage
- Low oil destruction efficiency

## Hunter abilities

| Ability | Ammo | Effect |
|---|---|---|
| Motion Sensor | 2 | Pings the Slick's location to all hunters |
| Oil Burner | 1 | Burns oil in a radius, creating a small temporary safe zone; refills weapon ammo |
| Dragline | 1 | Hidden trap, works like a fishing line. The Slick must pull to break it. Pings the hunter who placed it when triggered. Invisible to the Slick in oil until activated |

## Slick abilities

All Slick abilities have unlimited uses on short to mid cooldowns.

| Ability | Cooldown | Effect |
|---|---|---|
| Burst | Short | Large oil explosion that coats hunters in oil. Spread + weaken |
| Charge | Medium | Launches the Slick in one direction, leaves an oil trail on dry ground, deals **critical** damage to hunters standing in oil |
| Pull | Long | Leash. Pulls and drags a hunter for 4 seconds, medium damage. **Swim mode only.** Used to separate hunters |

## Slick behaviour

- Oil is the Slick's primary means of traversal
- In oil the Slick can **hide, heal, and kill more effectively**
- Oil supply is limited
- Oil replenishes by remaining **stationary in swim mode**
- Oil depletes when attacking and when laying trails
