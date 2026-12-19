# AGENTS.md

This repository holds the official **Hachimi World (基米天堂)** VRChat World project: **基米黑胶唱片行 · Hachimi Vinyl Lounge**.

Read the full product & technical specifications before making architectural or scene decisions:
- Product spec & milestones: `docs/spec.md`
- Technical architecture & `/vrc/*` integration contract: `docs/tech-integration.md`

## Current Stage & Immediate Goal

- **Stage**: **M0 — Environment setup & whitebox validation** (just transitioned from macOS planning to Windows Unity development).
- **M0 Done Criteria**:
  1. VCC Worlds project created in `unity/` using **Unity `2022.3.22f1`** (with Android Build Support installed).
  2. Essential packages installed via VCC: VRChat SDK - Worlds (with UdonSharp), ClientSim, AudioLink, and ProTV 3 (or VizVid).
  3. Minimal ProBuilder whitebox room (`Assets/_HachimiWorld/Scenes/WhiteboxTest.unity`) successfully builds & tests locally in VRChat (`Build & Test`).
  4. Verified 1 real audio track and 1 JPEG cover from `hachimi.world` playing/loading on both PC and Quest.

## Core Design Decisions (Locked)

- **Theme**: Cozy vinyl record shop / late-night listening lounge (single main floor ~14m × 10m + semi-open sleeping loft + hidden corner Easter egg room `"哦马基立，页面没路多"`).
- **Brand Palette** (matches Hachimi World client `ColorScheme.kt`):
  - Light wall / warm cream: `#EBE9E7`
  - Dark walnut / warm charcoal: `#2B2A25`
  - Primary accent (vibrant orange): `#FF7022`
  - Secondary accent (fresh green): `#94C33E`
- **Atmosphere Presets** (local per-player toggle): Late-Night Lounge (default), Rainy Night, Sunny Afternoon.
- **Asset Strategy**: Adapt a high-quality store / BOOTH / CC0 base scene (`Assets/ThirdParty/`) + custom Hachimi props (`Assets/_HachimiWorld/`).
  - **Licensing rule**: Keep all third-party assets strictly isolated under `Assets/ThirdParty/`. Never publish paid Unity Asset Store / BOOTH assets in a public repository.
- **Target Platforms**: **PC (Windows) + Quest / Android** cross-platform from day 1.

## Hard Technical Constraints (VRChat + Quest + Hachimi World)

1. **No dynamic `VRCUrl` construction**: All external URLs must be serialized in the Unity Inspector (fixed-slot URLs `/vrc/chart/{0..19}/cover.jpg`, `/vrc/chart/{0..19}/audio`, `/vrc/chart.json`, `/vrc/contributors.json`) or typed by players via `VRCUrlInputField`.
2. **`VRCImageDownloader` only accepts JPEG / PNG (never WebP)**: Hachimi World's origin covers are `.webp`, so the `/vrc/chart/{slot}/cover.jpg` gateway must serve 512×512 JPEG. Download covers sequentially with a `0.5s–1.0s` throttle to avoid VRChat rate limits.
3. **Audio format compatibility**: Origin songs may be `mp3`, `aac`, or `flac`. Always verify Quest AVPro compatibility; prefer MP3 / AAC-LC.
4. **Quest Performance Budget**:
   - Download size: ≤ 60 MB target (100 MB hard cap)
   - On-screen triangles: ≤ 100k Tris (PC ≤ 300k)
   - Realtime lights: 0–1 (bake ~95% of lighting with Lightmaps + Light Probes + Reflection Probes)
   - Shaders: Quest-compatible (`Standard Lite` / Mobile / Quest fallback); keep mirrors off by default.
5. **UdonSharp Networking**:
   - Prefer `BehaviourSyncMode.Manual` with explicit `RequestSerialization()` only on state changes.
   - Always support Late-Joiners (`OnDeserialization` restores active vinyl slot, playback mode, and screen UI).
   - Local-only UX settings (mirror mode, lighting preset, rain volume, soundboard mute) must NOT be networked.
6. **FM Radio Reservation (`#1603`)**:
   - The FM live-stream bridge is currently archived/deferred (`IDLE`) until `feat/radio` and this world mature.
   - Reserve `RadioTuner` slots (`ch0`–`ch2`) expecting `radio.hachimi.world` HLS (`640×360 @ 2~4fps H.264 + AAC-LC 48kHz 128kbps`, 8~10s `.ts` segments, ~20–30s live latency) and direct JPEG `/now-cover.jpg` + `live_now` delay-aligned metadata. Do not block world development on it.
7. **Untrusted URLs**: `hachimi.world` is not on VRChat's built-in URL whitelist. Include a clear in-world hint at Spawn and on player error states asking players to enable `Allow Untrusted URLs`.

## Repository Layout

```text
hachimi-world-vrchat/
├── AGENTS.md
├── README.md
├── docs/
│   ├── spec.md                  # Product spec, layout, MVP breakdown, milestones
│   └── tech-integration.md      # UdonSharp architecture & /vrc/* gateway spec
└── unity/                       # VCC Unity 2022.3.22f1 Worlds project (created in M0)
    └── Assets/
        ├── _HachimiWorld/       # All custom scenes, UdonSharp scripts, prefabs, materials, UI
        └── ThirdParty/          # Base scene & external assets (isolated)
```

## Final Review Protocol (QA Gate Only — Do Not Constrain Ideation)

- **Scope boundary**: Keep creative exploration, concepting, and initial building unconstrained and imaginative. Apply this strict review protocol **only during the final review / QA gate phase** before user handoff or VRChat upload.
- **Zero-Whitelist Automated Hard Geometry Gate (`SceneGeometryAuditor.RunFullSceneAudit`)**:
  - **Hard Pre-Upload Blocker**: `upload_private` MUST pass `SceneGeometryAuditor.RunFullSceneAudit(true)` with `Clips = 0`, `Floats = 0`, `Overhangs = 0`, `Sunks = 0`, `BadTilts = 0` before `BuildAndUpload` is allowed to run. Never rely on a hand-maintained pair allowlist for newly added props.
  - **All-vs-All OBB Sweep**: Auto-discovers every active prop/furniture root across the scene and runs exact sub-mesh 15-axis OBB (SAT) penetration checks (> 6 mm fails). Never add an accidental clip to `AllowedContactPairs` — fix the coordinates instead.
  - **5-Point Exact Mesh-Triangle Grounding & Overhang Check**: Extracts each prop's actual bottom-layer vertices and casts vertical rays against exact world-space triangles of all supporting surfaces (handles circular tables and narrow shelves accurately — catches floating, deep sinking, and edge overhangs).
  - **Uprightness / Tilt Sanity Check**: Flags any upright root tilted > 2° unless explicitly listed in `AllowedTiltedPropPrefixes`.
- **Mandatory 3-Angle Forensic Shots + Independent Red-Team Review**:
  - For every newly added or relocated prop, capture 3 close-up forensic renders via `SceneGeometryAuditor.CaptureForensicTriplet`:
    1. **True Orthographic Top-Down** (catches horizontal clipping & curved table/counter rim overhangs)
    2. **Table-Level Grazing Side Shot** (catches floating, sinking, base flushness & tilt)
    3. **Player 45° Oblique Shot** (catches visual occlusion, lighting, PBR sheen & UI legibility)
  - **No Self-Approval on Final QA**: Before presenting to the user or uploading, invoke an **independent read-only QA Reviewer subagent** (fresh context that did NOT author the placement coordinates) to inspect the audit log and all 3-angle forensic renders and report any defect.
- **UI Copywriting Standard**: Apply calm, concise, unambiguous Chinese UI copy (`ui-copywriting` principles — verb-first `InteractionText` without redundant "点击", consistent terminology, full-width Chinese punctuation, spaces between Chinese and Latin/numbers) during final polish.

## Git & Commit Conventions

Follow HachimiWorld conventions:
- Format: `[type](scope) Summary` (or `[type] Summary` when no single scope applies).
- Types: `feat`, `fix`, `chore`, `docs`, `perf`, `refactor`, `art`, `scene`.
- English imperative mood, capitalized first letter, no trailing period. Example: `[feat](udon) Add ChartManager sequential cover loader`.
- Keep Git LFS enabled (`git lfs install`) before committing binary art/audio assets.
