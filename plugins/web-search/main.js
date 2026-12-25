const words = (...parts) => encodeURIComponent(parts.filter(Boolean).join(" "));

player.command({
  name: "在 MusicBrainz 查找", nameEn: "Find on MusicBrainz",
  run([track]) { player.open("https://musicbrainz.org/search?type=recording&query=" + words(track.title, track.artist)); },
});

player.command({
  name: "搜索歌词", nameEn: "Search for lyrics",
  run([track]) { player.open(player.settings.engine + words(track.title, track.artist, player.language === "en" ? "lyrics" : "歌词")); },
});
