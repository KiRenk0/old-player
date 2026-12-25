# Writing Plugins

**English** | [中文](plugins.md)

A plugin is a single `.zip` containing `plugin.json` and, when code is needed, an optional `main.js`. The exact same zip installs on both Windows and Android without compilation.

## What Plugins Can Do (`api: 1`)

| Capability | Where |
|---|---|
| Visualisation presets (`feedback`, `bars`, `mist`) | `effects` in `plugin.json` |
| Custom GLSL fragment shader effects (`kind: "shader"`) | `effects` in `plugin.json` |
| Skin theme color overrides | `themes` in `plugin.json` |
| 10-band equaliser presets | `eqPresets` in `plugin.json` |
| Lyrics sources | `player.lyrics(fn)` in `main.js` |
| Album cover sources | `player.cover(fn)` in `main.js` |
| Song menu commands | `player.command({ name, nameEn, run })` in `main.js` |
| Playback events (`track`, `state`, `played`) | `player.on(event, fn)` in `main.js` |
| Periodic timers (min 1 minute, max 5) | `player.every(minutes, fn)` in `main.js` |
| Library query & playlist creation (opt-in consent) | `permissions: ["library"]` + `player.library` |

See the three bundled examples in [`plugins/`](../plugins) and the catalog in [`plugins/catalog.json`](../plugins/catalog.json).

## Minimal Example

`plugin.json`:

```json
{
  "api": 1,
  "id": "hello",
  "name": "你好",
  "nameEn": "Hello",
  "version": "1.0"
}
```

`main.js`:

```js
player.on("track", track => {
  player.message("Now playing: " + track.title);
});

player.command({
  name: "这首歌听过几次",
  nameEn: "Play count",
  run([track]) { player.message(track.title + ": " + track.playCount); },
});
```

## Additive `api: 1` Extensions

### Cover Sources (`player.cover`)
Return either a `data:image/...;base64,...` string (<= 2 MB) or an allowed `https://` URL (domain must be listed in `hosts`):

```js
player.cover(async track => {
  return null; // or "https://images.example.org/cover.jpg" or "data:image/png;base64,..."
});
```

### Skin JSON Theme Overrides (`themes`)
Override key colors on top of an existing skin (`wmp9`, `wmp10`, `wmp11`, `wmp12`, `winamp`, or `zune`):

```json
"themes": [
  {
    "id": "amber",
    "name": "琥珀",
    "nameEn": "Amber",
    "base": "wmp11",
    "accent": "#ffaa00",
    "frame": "#120d06",
    "paneBack": "#18120a",
    "paneText": "#fff2d6",
    "paneDim": "#a68e68",
    "barBack": "#1a130a"
  }
]
```

### Custom Shader Effects (`kind: "shader"`)
Provide a fragment shader body defining `void mainImage(out vec4 fragColor, in vec2 uv)` (or `void main()`). Available uniforms: `uAudio` (`sampler2D`), `uRes` (`vec2`), `uTime` (`float`), `uBand` (`vec4`: bass, mid, treble, level), `uBeat` (`float`), and `vUv` (`vec2`). If a shader fails to compile, the error is written to the local error log and the player safely falls back to spectrum bars.

### Library Permission (`permissions: ["library"]`)
Request `"permissions": ["library"]` in `plugin.json`. The user sees an explicit warning during installation before consenting. Sanitized track objects never expose local file paths or URIs.

```js
const favs = player.library.find({ minRating: 4, limit: 50 });
player.library.createPlaylist("Top Rated", favs.map(t => t.id));
```

### Periodic Timers (`player.every`)
Runs a callback every `minutes` (minimum 1 minute, up to 5 timers per plugin) while the plugin is enabled:

```js
player.every(15, async () => {
  // e.g. retry queued scrobbles
});
```

### Security & Limits
- Track objects never include file paths or URIs.
- `http.get` / `http.post` and cover URL downloads only allow HTTPS hosts listed in `hosts` (redirects are re-checked and auth headers are stripped on origin change).
- `player.open` only works inside a user-triggered `command`.
- `secret` settings are encrypted with DPAPI (Windows) or Android KeyStore.
- Compute limit 5 s per call, HTTP 20 s / 2 MB, storage 2 MB, log 200 lines.
