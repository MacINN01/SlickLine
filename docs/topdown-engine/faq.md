# FAQ

Source: <https://topdown-engine-docs.moremountains.com/faq.html> — paraphrased.

**Install / versions**
- Asset version must match a supported Unity version — check the Releases page.
- Dependency installer runs on import; if it fails, `Tools > More Mountains > Welcome To TopDown
  Engine`.
- Unity lets an asset ship `ProjectSettings` but not `Packages/manifest.json`, which is why
  dependencies install separately.
- Cinemachine and PostProcessing are required packages.

**Minimal setup**
- Two minimal demo scenes contain only the essential prefabs — use them to test a device.
- Demo scenes with large textures (4096×4096) are not mobile-appropriate benchmarks.

**Input**
- Keyboard and Xbox PC gamepad supported out of the box; other pads are a normal Unity input
  config problem.
- Axes live in `Edit > Project Settings > Input Manager`.
- Mobile controls call `InputManager` methods directly (`Jump()`, `RunStart()`, …).

**Licence**
- Modify the code freely, use across multiple projects, ship commercial games.
- Do not redistribute the asset contents, and do not upload the unmodified asset to any store.
- All C#.

**Performance**
- Mobile crashes are usually performance: disable camera post effects (blur, depth of field).
- Test in editor, then the minimal scene on device.

**Support**
- Video tutorials and separate API docs exist. The author states they do not take feature requests,
  paid or otherwise.
