// Original VideoMixer demo · MIT. Uniforms: iTime, iResolution.
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=(fragCoord*2.0-iResolution.xy)/iResolution.y;
    vec2 origin=vec2(sin(iTime*.3),cos(iTime*.4))*.25;
    float a=.5+.5*sin(length(p-origin)*55.);
    float b=.5+.5*sin(length(p+origin)*57.);
    color=vec4(mix(vec3(.04,.025,.07),vec3(1.,.55,.18),a*b),1.);
}
