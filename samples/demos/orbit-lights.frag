// Original VideoMixer demo · MIT. Uniforms: iTime, iResolution.
void mainImage(out vec4 color, in vec2 fragCoord) {
    vec2 p=(fragCoord*2.0-iResolution.xy)/iResolution.y; vec3 rgb=vec3(0);
    for(int i=0;i<9;i++) {
        float k=float(i), a=k*6.2831853/9.0+iTime*.4;
        vec2 q=vec2(cos(a),sin(a))*(.5+.1*sin(iTime+k));
        rgb+=exp(-length(p-q)*23.0)*(.5+.5*cos(k+vec3(0,2,4)));
    }
    color=vec4(rgb,clamp(max(rgb.r,max(rgb.g,rgb.b)),0.0,1.0));
}
