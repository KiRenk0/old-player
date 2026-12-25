// Exercises everything in shared/plugin-api.js. PluginTests.cs and PluginTest.kt expect the same messages from it.
class Counter { #n = 0; next() { return ++this.#n; } }
const counter = new Counter();

player.on("track", t => player.message(`track ${counter.next()}: ${t.title} / ${t.artist} / ${t.durationMs} / ${t.uri}`));
player.on("state", () => { throw new Error("broken on purpose"); });
player.on("state", async s => { await null; player.message("state " + s.playing); });
player.on("played", p => {
  storage.set("plays", storage.get("plays", 0) + 1);
  player.message(`played ${p.track.title} ${p.startedAt} ${p.listenedMs} total ${storage.get("plays")}`);
});

player.lyrics(() => { throw new Error("no luck"); });
player.lyrics(async t => {
  if (t.title === "loop") for (;;);
  if (t.title === "never") await new Promise(() => {});
  if (t.title === "file") return http.get("file:///etc/passwd").text;
  const { server, token } = player.settings;
  const r = http.post(server + "/lyrics", { title: t.title }, { headers: { "X-Token": token } });
  return r.ok ? r.json().lyrics : null;
});

player.command({ name: "命令", nameEn: "Command", run(tracks) {
  const { server, loud } = player.settings;
  player.message(`command ${tracks.map(t => t.title).join("+")} ${server} ${loud}`);
  player.message(`now ${player.current?.title ?? "nothing"} ${player.playing} ${player.positionMs}`);
  player.seek(1234.4);
  player.next();
  player.open("https://example.org/?q=" + encodeURIComponent(tracks[0].title));
} });
player.command({ name: "失败", nameEn: "Failing", run() { missing(); } });

console.log("ready", typeof require, typeof __host, { api: 1 });
