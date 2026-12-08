# HIT consistency repair

- Limb hold haptics now subscribe to per-limb false-to-true HIT transitions during the hold window. No pulse is emitted by delayed return judgement, which previously looked up the next repetition's limb pair. Leaving and re-entering HIT (including signal recovery) rearms the relevant limb. Continuous HIT does not repeatedly pulse.
- Bird Dog / Dead Bug hold credit and the star visual use the same endpoint predicate. The former extra low-pose prerequisite and stricter whole-pose gate could reject a visibly successful HIT and produce zero hold credit. Both active limbs must be HIT to earn hold time.
- Repetition games collect actual note/transport/round HIT results. With all required HITs and sufficient tracked data, the final score is at least 95. Missing input cannot publish a valid score; MISS or unjudged notes do not earn the all-HIT floor. Static holds remain proportional to valid hold time. Curve games retain their existing 100-point on-track scoring.
- HIT evidence survives per-set snapshots and aggregation. Score mapping version is hit-consistent_hold-ratio_v3.
- Numeric gameplay scores and last-score captions are hidden; HIT/MISS cues, timing, repetitions and final result reports remain available. Coach-only score popups are unchanged.

Validation: HitConsistencyVerification.Run replays both recorded hold scenes at 3/20/45 seconds x2, checks late entry, independent limbs, signal loss/recovery, pause, actual localhost motor HTTP endpoints, and 18 game HUDs. Both holds score 100 for the recorded reference poses. HitConsistencyVerification.Contracts includes pure HIT/miss/no-data/multi-set checks, existing score regression and 227 integration checks. ScoreDeliveryVerification passes all 18 game bindings, UI/export equality and immutable result snapshots (168 checks).

Tests use synthetic skeletons and a loopback HTTP motor receiver, not wearable hardware. No doctor, NativeAndroid, prescription/rest/navigation or scene assets are changed.
