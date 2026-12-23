// Original VideoMixer demo · MIT. Uniforms: iTime, iResolution.
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 uv=fragCoord/iResolution.y*10.0;
    vec2 q=abs(fract(uv)-.5);
    float line=1.0-smoothstep(.015,.055,min(q.x,q.y));
    float pulse=.5+.5*sin(uv.x*.9+uv.y*.7-iTime*2.0);
    vec3 tint=mix(vec3(.04,.3,.8),vec3(.1,1.,.6),pulse);
    color=vec4(tint*(.03+line*pulse),1.0);
}
