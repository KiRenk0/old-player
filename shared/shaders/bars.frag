// Classic bars with falling peaks. Drawn straight to the screen, no feedback.
in vec2 vUv;
out vec4 oColor;
uniform vec4 uBars;   // bar count, gap 0..1, segment count (0 = solid), reflection height 0..1

void main() {
    float floorY = uBars.w;
    bool below = vUv.y < floorY;
    float y = below ? (floorY - vUv.y) / max(floorY, 0.001) * 0.6 : (vUv.y - floorY) / (1.0 - floorY);

    float x = vUv.x * uBars.x;
    float id = floor(x);
    float inBar = step(uBars.y * 0.5, fract(x)) * step(fract(x), 1.0 - uBars.y * 0.5);
    vec2 v = bar((id + 0.5) / uBars.x);

    float cell = 1.0;
    float level = v.x;
    if (uBars.z > 0.5) {
        cell = step(0.22, fract(y * uBars.z));
        level = ceil(v.x * uBars.z) / uBars.z * step(0.004, v.x);
    }
    vec3 c = mix(uPal0, uPal1, smoothstep(0.0, 0.55, y));
    c = mix(c, uPal2, smoothstep(0.5, 1.0, y));
    // A soft highlight down each bar gives it the rounded, glassy look.
    float shine = 0.75 + 0.45 * smoothstep(0.5, 0.0, abs(fract(x) - 0.35));
    vec3 col = c * shine * step(y, level) * cell * inBar;

    float thick = 2.5 / (uRes.y * (1.0 - floorY));
    col += uPal3 * inBar * step(abs(y - v.y - thick), thick) * step(0.004, v.y);
    if (below) col *= 0.38 * (1.0 - y / 0.6);
    oColor = vec4(col, 1.0);
}
