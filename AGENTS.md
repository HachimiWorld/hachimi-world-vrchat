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
- **Item-by-Item Multi-Angle Audit**: Enumerate every visible object/prop in the world zone-by-zone and inspect each one across four checks:
  1. **Intent & logic**: Does the object belong here and serve a clear visual, storytelling, or interactive purpose?
  2. **Placement & grounding**: Is it flush on its supporting surface (no unintended floating, awkward tilt, or reversed normal/orientation)?
  3. **Clipping & collision**: Zero mesh interpenetration (`TOTAL_PAIRWISE_CLIPS = 0`), accurate colliders, and unobstructed VR seat exit points.
  4. **Actual rendered appearance**: Verify from multiple camera angles (and across all atmosphere presets / mirrors where applicable) for shader, lighting, PBR sheen, particle, and UI legibility issues.
- **UI Copywriting Standard**: Apply calm, concise, unambiguous Chinese UI copy (`ui-copywriting` principles — verb-first `InteractionText` without redundant "点击", consistent terminology, full-width Chinese punctuation, spaces between Chinese and Latin/numbers) during final polish.

## Git & Commit Conventions

Follow HachimiWorld conventions:
- Format: `[type](scope) Summary` (or `[type] Summary` when no single scope applies).
- Types: `feat`, `fix`, `chore`, `docs`, `perf`, `refactor`, `art`, `scene`.
- English imperative mood, capitalized first letter, no trailing period. Example: `[feat](udon) Add ChartManager sequential cover loader`.
- Keep Git LFS enabled (`git lfs install`) before committing binary art/audio assets.
