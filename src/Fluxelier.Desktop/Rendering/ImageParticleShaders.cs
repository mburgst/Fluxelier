namespace Fluxelier.Desktop.Rendering;

internal static class ImageParticleShaders
{
    private const string Layout = """
        uniform sampler2D uTexture;
        uniform vec3 iResolution;
        uniform float iTime;
        uniform ivec2 uGrid;
        uniform float uAmount;
        uniform float uMotion;
        uniform float uMinRadius;
        const vec2 corners[6] = vec2[6](vec2(-1,-1), vec2(1,-1), vec2(1,1),
            vec2(-1,-1), vec2(1,1), vec2(-1,1));

        struct Particle { vec2 center; vec4 color; float sizeSeed; };
        vec2 pixelAspect() { return iResolution.yy / iResolution.xy; }
        ivec2 cellAt(int index) { return ivec2(index % uGrid.x, index / uGrid.x); }

        Particle particleAt(int index) {
            ivec2 cell = cellAt(index);
            uint id = uint(index + 1) * 701597u;
            id = (id ^ (id >> 13u)) * 144763817u;
            id ^= id >> 16u;
            vec2 random = vec2(float(id & 1023u), float((id >> 10u) & 1023u)) / 1023.0;
            vec2 sourceUv = (vec2(cell) + mix(vec2(.25), vec2(.75), random)) / vec2(uGrid);

            const float tau = 6.28318531;
            float angle = tau * (random.x + iTime * uMotion * .25);
            vec2 drift = vec2(cos(angle), sin(angle)) * mix(.025, .21, random.y);
            vec2 center = sourceUv + uAmount * (drift * pixelAspect() + (sourceUv - .5) * .14);
            return Particle(center, textureLod(uTexture, sourceUv, 0.0), random.x);
        }
        """;

    public static string Vertex(bool es) => ShaderLibrary.Header(es) + Layout + "\n" + """
        uniform float uDotSize;
        out vec2 vDot;
        flat out vec4 vColor;
        void main() {
            Particle point = particleAt(gl_InstanceID);
            vColor = point.color;
            float radius = mix(.16, .5, uDotSize) * mix(.7, 1.3, point.sizeSeed) / float(uGrid.y);
            vDot = corners[gl_VertexID];
            gl_Position = vec4((point.center + vDot * max(radius, uMinRadius) * pixelAspect()) * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    public static string Dots(bool es) => ShaderLibrary.Header(es) + """
        in vec2 vDot;
        flat in vec4 vColor;
        out vec4 outputColor;
        void main() {
            float distanceToCenter = length(vDot);
            float edge = clamp(fwidth(distanceToCenter), .015, .8);
            outputColor = vColor * (1.0 - smoothstep(1.0 - edge, 1.0, distanceToCenter));
        }
        """;

    public static string LinkVertex(bool es) => ShaderLibrary.Header(es) + Layout + "\n" + """
        uniform float uLinkStrength;
        uniform float uLinkReach;
        out vec4 vLinkColor;
        out float vAcross;

        void main() {
            // Each source cell owns the link to its right and next-row neighbors once.
            int index = gl_InstanceID >> 1;
            bool horizontal = (gl_InstanceID & 1) == 0;
            ivec2 cell = cellAt(index);
            if (horizontal ? cell.x == uGrid.x - 1 : cell.y == uGrid.y - 1) {
                gl_Position = vec4(2.0, 2.0, 0.0, 1.0);
                vLinkColor = vec4(0.0);
                vAcross = 0.0;
                return;
            }

            Particle a = particleAt(index);
            Particle b = particleAt(index + (horizontal ? 1 : uGrid.x));
            vec2 aspect = pixelAspect();
            vec2 direction = (b.center - a.center) / aspect;
            float distance = length(direction);
            float fade = 1.0 - smoothstep(uLinkReach * .25, uLinkReach, distance);
            float alpha = min(a.color.a, b.color.a) * uLinkStrength * fade;
            if (alpha <= .00001 || distance <= .00001) {
                gl_Position = vec4(2.0, 2.0, 0.0, 1.0);
                vLinkColor = vec4(0.0);
                vAcross = 0.0;
                return;
            }

            vec2 corner = corners[gl_VertexID];
            bool end = corner.x > 0.0;
            vec4 endpoint = end ? b.color : a.color;
            vLinkColor = endpoint * (alpha / endpoint.a);
            vAcross = corner.y;
            vec2 crosswise = vec2(-direction.y, direction.x) / distance;
            vec2 position = (end ? b.center : a.center) + crosswise * aspect * (corner.y * uMinRadius);
            gl_Position = vec4(position * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    public static string Links(bool es) => ShaderLibrary.Header(es) + """
        in vec4 vLinkColor;
        in float vAcross;
        out vec4 outputColor;
        void main() {
            outputColor = vLinkColor * (1.0 - smoothstep(.14, 1.0, abs(vAcross)));
        }
        """;

    public static string Composite(bool es) => ShaderLibrary.Header(es) + BlendShaders.EffectMix + """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uFiltered;
        uniform float uAmount;
        uniform float uMix;
        void main() {
            vec4 source = texture(uTexture, vUv);
            vec4 dots = texture(uFiltered, vUv);
            outputColor = fluxMix(source, dots, uMix * smoothstep(0.0, .64, uAmount));
        }
        """;
}
