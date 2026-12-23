// Original VideoMixer demo · MIT. Uniforms: iTime, iResolution.
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=(fragCoord*2.0-iResolution.xy)/iResolution.y*4.0;
    float row=floor(p.y/1.5); p.x+=mod(row,2.0)*.8660254;
    vec2 cell=vec2(mod(p.x+.8660254,1.7320508)-.8660254,mod(p.y+.75,1.5)-.75);
    float edge=max(abs(cell.x)*.8660254+abs(cell.y)*.5,abs(cell.y));
    float line=exp(-abs(edge-(.45+.12*sin(iTime*1.5+row)))*55.0);
    color=vec4(mix(vec3(.025,.02,.09),vec3(.75,.28,1.),line),1.);
}
