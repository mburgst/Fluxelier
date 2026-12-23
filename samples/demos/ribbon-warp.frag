// Original VideoMixer demo · MIT. Uniforms: iTime, iResolution.
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=(fragCoord*2.0-iResolution.xy)/iResolution.y;
    float wave=p.y+sin(p.x*2.5+iTime*.7)*.3;
    float bands=pow(.5+.5*cos(wave*16.0-iTime),5.0);
    vec3 rgb=.5+.5*cos(vec3(0,2,4)+p.x*2.0+iTime*.25);
    color=vec4(rgb*(.03+bands*.97),1.0);
}
