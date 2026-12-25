// https://listenbrainz.readthedocs.io/en/latest/users/api/core.html#post--1-submit-listens
const ADDRESS = "https://api.listenbrainz.org/1/submit-listens";
const BATCH = 50, KEEP = 1000;

function describe(track) {
  const about = { artist_name: track.artist, track_name: track.title };
  if (track.album) about.release_name = track.album;
  about.additional_info = { media_player: "Old Player", duration_ms: track.durationMs };
  if (track.trackNo > 0) about.additional_info.tracknumber = track.trackNo;
  return about;
}

const usable = track => track.artist !== "" && track.title !== "";

function send(type, listens) {
  return http.post(ADDRESS, { listen_type: type, payload: listens }, { headers: { Authorization: "Token " + player.settings.token } });
}

player.on("track", track => {
  const { token, now } = player.settings;
  if (token && now && usable(track)) send("playing_now", [{ track_metadata: describe(track) }]);
});

player.on("played", ({ track, startedAt }) => {
  if (!usable(track)) return;
  const waiting = storage.get("waiting", []);
  waiting.push({ listened_at: Math.floor(startedAt / 1000), track_metadata: describe(track) });
  storage.set("waiting", waiting.slice(-KEEP));
  flush();
});

function flush() {
  if (!player.settings.token) return;
  let waiting = storage.get("waiting", []);
  while (waiting.length > 0) {
    const answer = send("import", waiting.slice(0, BATCH));
    if (answer.status === 401) { player.message(player.language === "en" ? "ListenBrainz does not accept the token" : "ListenBrainz 不接受这个令牌"); return; }
    // 400 means this batch will never be accepted. Anything else is worth another try later.
    if (!answer.ok && answer.status !== 400) { console.warn("ListenBrainz answered", answer.status); return; }
    if (!answer.ok) console.error("Dropped by ListenBrainz:", answer.text);
    waiting = waiting.slice(BATCH);
    storage.set("waiting", waiting);
  }
}
