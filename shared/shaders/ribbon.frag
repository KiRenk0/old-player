in vec2 vAcross;
flat in float vCopy;
out vec4 oColor;
uniform vec4 uInk;   // palette speed, palette spread along the line, brightness, level response

void main() {
    float d = abs(vAcross.x);
    float core = smoothstep(0.55, 0.15, d);
    float halo = exp(-d * d * 4.5) * smoothstep(1.0, 0.8, d);
    vec3 c = palette(uTime * uInk.x + vAcross.y * uInk.y + vCopy * 0.17);
    float lit = uInk.z * mix(1.0, 0.25 + 1.2 * uBand.w + 0.5 * uBeat, uInk.w);
    oColor = vec4((c * halo * 0.7 + mix(c, vec3(1.0), 0.45) * core) * lit, 1.0);
}
