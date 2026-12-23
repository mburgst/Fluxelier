// Original VideoMixer demo · MIT. Uniforms: iTime, iResolution.
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=(fragCoord*2.0-iResolution.xy)/iResolution.y;
    float a=atan(p.y,p.x), r=length(p), blades=pow(.5+.5*cos(a*12.+sin(r*5.-iTime)*2.),6.);
    vec3 rgb=mix(vec3(.01,.07,.09),vec3(.1,1.,.65),blades*exp(-r*.6));
    color=vec4(rgb,1.);
}
