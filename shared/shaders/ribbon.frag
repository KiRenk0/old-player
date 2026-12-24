in vec2 vAcross;
flat in float vCopy;
out vec4 oColor;
uniform vec4 uInk;   // palette position, spread along the line, brightness, glow (0 = crisp line, 1 = soft tube)

void main() {
    float d = abs(vAcross.x);
    vec3 c = palette(uInk.x + vAcross.y * uInk.y + vCopy * uInk.y * 0.37);
    float crisp = smoothstep(1.0, 0.45, d);
    float tube = exp(-d * d * 4.0) * smoothstep(1.0, 0.75, d);
    float a = mix(crisp, tube, uInk.w);
    c = mix(c, vec3(1.0), 0.35 * uInk.w * smoothstep(0.4, 0.0, d));
    oColor = vec4(c * uInk.z * a, a);   // premultiplied: works for both over and max blending
}
