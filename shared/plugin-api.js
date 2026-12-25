// What plugins see, the same on Windows and Android. Runs before a plugin's main.js; docs/plugins.md describes it.
// The player provides one function, __host(name, json), which answers {"value": …} or {"error": "…"} as JSON,
// and calls __dispatch(name, data) and then __answer(). In between, finished promises get their turn.
(function (global) {
  "use strict";
  const host = global.__host;
  delete global.__host;

  function call(name, data) {
    const answer = JSON.parse(host(name, JSON.stringify(data === undefined ? null : data)));
    if (answer.error !== undefined) throw new Error(answer.error);
    return answer.value;
  }

  function show(value) {
    if (typeof value === "string") return value;
    if (value instanceof Error) return value.stack ? value.name + ": " + value.message + "\n" + value.stack : String(value);
    try { return JSON.stringify(value) ?? String(value); } catch { return String(value); }
  }
  const log = level => (...parts) => { call("log", { level, text: parts.map(show).join(" ") }); };
  const console = Object.freeze({ log: log("info"), info: log("info"), warn: log("warn"), error: log("error") });

  const events = { track: [], state: [], played: [] };
  const lyrics = [];
  const covers = [];
  const commands = [];
  const timers = [];

  function needFunction(f, where) { if (typeof f !== "function") throw new TypeError(where + " needs a function"); }
  const control = action => () => { call("control", { action, ms: 0 }); };

  const player = Object.freeze({
    on(event, act) {
      if (!Object.hasOwn(events, event)) throw new Error("There is no event \"" + event + "\". Events: " + Object.keys(events).join(", "));
      needFunction(act, "player.on");
      events[event].push(act);
    },
    lyrics(find) { needFunction(find, "player.lyrics"); lyrics.push(find); },
    cover(find) { needFunction(find, "player.cover"); covers.push(find); },
    every(minutes, fn) {
      needFunction(fn, "player.every");
      if (timers.length >= 5) throw new Error("At most 5 timers per plugin");
      const m = Math.max(1, Number(minutes) || 1);
      timers.push({ minutes: m, fn });
    },
    library: Object.freeze({
      find(filter) { return call("library.find", filter || {}); },
      createPlaylist(name, trackIds) { return call("library.createPlaylist", { name: String(name || ""), trackIds: Array.isArray(trackIds) ? trackIds : [] }); },
    }),
    command(entry) {
      needFunction(entry && entry.run, "player.command: run");
      if (typeof entry.name !== "string" || entry.name === "") throw new TypeError("player.command needs a name");
      commands.push({ name: entry.name, nameEn: String(entry.nameEn || entry.name), run: entry.run });
    },

    get current() { return call("state").track; },
    get playing() { return call("state").playing; },
    get positionMs() { return call("state").positionMs; },
    play: control("play"), pause: control("pause"), toggle: control("toggle"), stop: control("stop"),
    next: control("next"), previous: control("previous"),
    seek(ms) { call("control", { action: "seek", ms: Math.max(0, Math.round(Number(ms) || 0)) }); },

    message(text) { call("message", String(text)); },
    open(url) { call("open", String(url)); },

    get settings() { return call("settings"); },
    get language() { return call("about").language; },
    get platform() { return call("about").platform; },
    get version() { return call("about").version; },
  });

  function request(method, url, body, options) {
    const headers = {};
    for (const [name, value] of Object.entries((options && options.headers) || {})) headers[name] = String(value);
    if (body !== undefined && body !== null && typeof body !== "string") {
      body = JSON.stringify(body);
      if (!Object.keys(headers).some(h => h.toLowerCase() === "content-type")) headers["Content-Type"] = "application/json";
    }
    const answer = call("http", { method, url: String(url), headers, body: body ?? null });
    return Object.freeze({
      status: answer.status, ok: answer.status >= 200 && answer.status < 300, text: answer.text,
      json() { return JSON.parse(answer.text); },
    });
  }
  const http = Object.freeze({
    get(url, options) { return request("GET", url, null, options); },
    post(url, body, options) { return request("POST", url, body, options); },
  });

  const storage = Object.freeze({
    get(key, otherwise) { const v = call("load", String(key)); return v === null ? otherwise : JSON.parse(v); },
    set(key, value) { call("save", { key: String(key), value: value === undefined || value === null ? null : JSON.stringify(value) }); },
  });

  Object.assign(global, { player, http, storage, console });

  const work = {
    describe() { return { lyrics: lyrics.length > 0, covers: covers.length > 0, events: Object.keys(events).filter(e => events[e].length > 0), commands: commands.map(c => ({ name: c.name, nameEn: c.nameEn })), timers: timers.map(t => t.minutes) }; },
    async event({ name, data }) {
      for (const act of events[name]) try { await act(data); } catch (e) { console.error(e); }
    },
    async lyrics(track) {
      for (const find of lyrics) try {
        const text = await find(track);
        if (typeof text === "string" && text.trim() !== "") return text;
      } catch (e) { console.error(e); }
      return null;
    },
    async cover(track) {
      for (const find of covers) try {
        const result = await find(track);
        if (typeof result === "string" && result.trim() !== "") return result.trim();
      } catch (e) { console.error(e); }
      return null;
    },
    async timer({ index }) {
      try { await timers[index].fn(); } catch (e) { console.error(e); }
    },
    async command({ index, tracks }) { await commands[index].run(tracks); },
  };

  let answer = null;
  global.__dispatch = function (name, data) {
    const mine = answer = { pending: true };
    const done = result => { if (answer === mine) answer = result; };
    (async () => work[name](data))().then(value => done({ value: value === undefined ? null : value }), e => done({ error: show(e) }));
  };
  global.__answer = () => JSON.stringify(answer.pending ? { error: "The plugin waits for a promise that nothing will settle" } : answer);
  for (const name of ["__dispatch", "__answer"]) Object.defineProperty(global, name, { writable: false, configurable: false, enumerable: false });
})(globalThis);
