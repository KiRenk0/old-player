// Prepended to every shader after the platform header (GLSL 330 or ES 300).
// uAudio is 1024x2: row 0 = waveform L, waveform R (-1..1), spectrum L, spectrum R (0..1);
//                   row 1 = bar level, bar peak (0..1), smoothed waveform L and R (-1..1).
uniform sampler2D uAudio;
uniform vec2  uRes;     // pixels of the current target
uniform float uTime;    // seconds
uniform float uStep;    // elapsed frames at 60 fps; keeps motion the same at any refresh rate
uniform vec4  uBand;    // bass, mid, treble, overall level (0..1)
uniform float uBeat;    // jumps to 1 on a beat, then decays
uniform vec3  uPal0;
uniform vec3  uPal1;
uniform vec3  uPal2;
uniform vec3  uPal3;

const float TAU = 6.28318530718;

vec4 wave(float t) { return texture(uAudio, vec2(clamp(t, 0.0005, 0.9995), 0.25)); }
vec2 bar(float t)  { return texture(uAudio, vec2(clamp(t, 0.0005, 0.9995), 0.75)).rg; }
vec2 soft(float t) { return texture(uAudio, vec2(clamp(t, 0.0005, 0.9995), 0.75)).ba; }

// Cyclic palette lookup.
vec3 palette(float t) {
    t = fract(t) * 4.0;
    vec3 a = mix(uPal0, uPal1, smoothstep(0.0, 1.0, t));
    a = mix(a, uPal2, smoothstep(1.0, 2.0, t));
    a = mix(a, uPal3, smoothstep(2.0, 3.0, t));
    return mix(a, uPal0, smoothstep(3.0, 4.0, t));
}

mat2 rot(float a) { float c = cos(a), s = sin(a); return mat2(c, -s, s, c); }

vec3 hueShift(vec3 c, float a) {
    const vec3 k = vec3(0.57735);
    return c * cos(a) + cross(k, c) * sin(a) + k * dot(k, c) * (1.0 - cos(a));
}

float hash(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
