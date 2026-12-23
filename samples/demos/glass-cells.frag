// Original VideoMixer demo · MIT. Uniforms: iTime, iResolution.
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=fragCoord/iResolution.y*7., cell=floor(p), q=fract(p)-.5;
    float radius=.25+.08*sin(iTime+cell.x*.8+cell.y);
    float ring=exp(-abs(length(q)-radius)*65.);
    vec3 tint=.5+.5*cos(vec3(0.,2.,4.)+cell.x*.5+cell.y*.7+iTime*.2);
    color=vec4(tint,ring*.85);
}
