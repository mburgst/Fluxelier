// Original VideoMixer demo · MIT. Uniforms: iTime, iResolution.
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=fragCoord/iResolution.y; vec3 rgb=vec3(.01,.025,.07);
    for(int i=0;i<22;i++) {
        float k=float(i), x=fract(sin(k*12.17)*431.1)*iResolution.x/iResolution.y;
        float y=fract(k*.618-iTime*(.08+.01*mod(k,5.)));
        vec2 d=(p-vec2(x,y))*vec2(1.,.45);
        rgb+=exp(-length(d)*170.)*vec3(.5+.5*sin(k),.7,1.);
    }
    color=vec4(rgb,1.);
}
