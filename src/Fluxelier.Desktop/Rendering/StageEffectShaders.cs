namespace Fluxelier.Desktop.Rendering;

// Each body uses the standard effect input and wet/dry mix. Spatial samples carry
// their own premultiplied coverage through the transform.
internal static class StageEffectShaders
{
    internal const string AutoScroll = """
        float angle = u_direction * 6.2831853;
        vec2 axis = vec2(cos(angle), sin(angle));
        // Snap the cardinal axes so a long show cannot drift into the next row.
        axis *= step(vec2(.000001), abs(axis));
        vec2 travel = axis * (u_offset + iTime * (2.0 * u_speed));
        vec2 tile = vUv * (1.0 + 7.0 * u_tiles) - mod(travel, 2.0);
        vec2 uv = u_edges < .5 ? fract(tile) : 1.0 - abs(mod(tile, 2.0) - 1.0);
        result = mix(original, sampleAt(uv), uAmount);
        """;

    internal const string PolarWarp = """
        vec2 aspect = iResolution.xy / min(iResolution.x, iResolution.y);
        vec2 point = (vUv - vec2(u_centerX, 1.0 - u_centerY)) * aspect;
        float turn = abs(point.x) < .000001 ? sign(point.y) * .25 : atan(point.y, point.x) / 6.2831853;
        float copies = 1.0 + floor(.5 + 7.0 * u_copies);
        float radius = length(point) / (.10 + u_radius);
        vec2 uv = vec2(fract((turn - u_rotation) * copies), 1.0 - abs(mod(radius, 2.0) - 1.0));
        result = mix(original, sampleAt(uv), uAmount);
        """;

    internal const string CameraShake = """
        float phase = iTime * (125.663706 * u_speed);
        vec2 drift = .63 * vec2(sin(phase + .3), cos(.83 * phase))
                   + .37 * vec2(cos(1.71 * phase), sin(1.31 * phase - .4));
        drift *= vec2(u_axis > .75 ? 0.0 : 1.0, u_axis < .25 ? 0.0 : 1.0);
        float angle = u_roll * uAmount * .20943951 * sin(.61 * phase + .6);
        vec2 aspect = iResolution.xy / min(iResolution.x, iResolution.y);
        vec2 point = mat2(cos(angle), sin(angle), -sin(angle), cos(angle)) * ((vUv - .5) * aspect);
        vec2 uv = .5 + (point + drift * (.10 * uAmount)) / aspect;
        result = sampleAt(1.0 - abs(mod(uv, 2.0) - 1.0));
        """;

    // A repeatable unsigned seed for each canvas cell. Only Block shuffle adds a time step.
    private const string CellSeed = """
        uint seed = cell.x * 719u + cell.y * 23101u + tick * 41281u + 1237u;
        seed = (seed ^ (seed >> 11u)) * 11283199u;
        seed = (seed ^ (seed >> 15u)) * 17891137u;
        vec2 randomPoint = vec2(seed & 4095u, (seed >> 12u) & 4095u) / 4095.0;
        """;

    internal const string Stipple = """
        float spacing = max(2.0, min(iResolution.x, iResolution.y) * (.006 + .054 * u_spacing));
        vec2 grid = vUv * iResolution.xy / spacing;
        uvec2 cell = uvec2(floor(grid));
        uint tick = 0u;
        """ + "\n" + CellSeed + "\n" + """
        float limit = .09 + .39 * u_size;
        vec2 center = .5 + (randomPoint * 2.0 - 1.0) * u_jitter * (.49 - limit);
        float light = dot(rgb, vec3(.2126, .7152, .0722));
        bool paper = u_ground > .25 && u_ground < .75;
        float radius = limit * sqrt(.15 + .85 * (paper ? 1.0 - light : light));
        float distanceFromEdge = (length(fract(grid) - center) - radius) * spacing;
        float ink = 1.0 - smoothstep(-.55, .55, distanceFromEdge);
        vec4 ground = u_ground > .75 ? vec4(0.0) : premul(vec3(paper ? 1.0 : 0.0), a);
        result = mix(original, mix(ground, original, ink), uAmount);
        """;

    internal const string BlockShuffle = """
        float size = min(iResolution.x, iResolution.y) * (.01 + .19 * u_size);
        uvec2 cell = uvec2(floor(vUv * iResolution.xy / (size * vec2(2.0, 1.0))));
        uint tick = uint(floor(max(0.0, iTime) * (32.0 * u_speed)));
        """ + "\n" + CellSeed + "\n" + """
        float chance = float(seed >> 24u) / 256.0;
        if (chance < u_density) {
            vec2 shift = (randomPoint - .5) * uAmount * vec2(1.0, .45);
            vec2 uv = fract(vUv + shift);
            result = sampleAt(uv);
            if (u_split > 0.0) {
                vec2 slip = vec2(shift.x * u_split * .35, 0.0);
                vec4 red = sampleAt(fract(uv + slip));
                vec4 blue = sampleAt(fract(uv - slip));
                vec3 split = vec3(straight(red).r, straight(result).g, straight(blue).b);
                result = premul(split, result.a);
            }
        }
        """;
}
