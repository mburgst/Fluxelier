// Original VideoMixer example, MIT. Supported uniforms: iTime, iResolution.
// Do not add #version, uniform declarations, main(), or iChannel inputs.
void mainImage(out vec4 color, in vec2 fragCoord)
{
    vec2 p = (2.0 * fragCoord - iResolution.xy) / iResolution.y;
    float glow = exp(-length(p) * (2.0 + sin(iTime)));
    vec3 tint = 0.5 + 0.5 * cos(iTime * 0.4 + vec3(0.0, 2.0, 4.0));
    color = vec4(tint * glow, 1.0);
}
