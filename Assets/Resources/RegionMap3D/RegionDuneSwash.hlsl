#ifndef REGION_DUNE_SWASH_INCLUDED
#define REGION_DUNE_SWASH_INCLUDED

float DuneSwashHash(float2 p)
{
    p = frac(p * float2(0.1031, 0.1099));
    p += dot(p, p.yx + 23.31);
    return frac((p.x + p.y) * p.x);
}

float DuneSwashNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f *= f * (3.0 - 2.0 * f);
    return lerp(lerp(DuneSwashHash(i), DuneSwashHash(i + float2(1, 0)), f.x),
        lerp(DuneSwashHash(i + float2(0, 1)), DuneSwashHash(i + 1.0), f.x), f.y);
}

// x is the connected film and y is foam, both on the same time axis as the shallow sea.
half2 DuneSwash(float2 p, float heightFromTide, float time)
{
    float lag = 0.31 * sin(p.x * 0.105 + p.y * 0.03) + 0.17 * sin(p.x * 0.29);
    float phase = frac((max(time, 0.0) + 0.53 + lag) / 6.55);
    float wave = smoothstep(0.07, 0.36, phase) * (1.0 - smoothstep(0.38, 0.90, phase));
    float lobe = 0.74 + 0.37 * DuneSwashNoise(float2(p.x * 0.21, p.y * 0.16));
    float edge = -0.13 + 0.64 * wave * lobe;
    float separation = edge - heightFromTide;
    half film = smoothstep(-0.024, 0.06, separation) * smoothstep(0.04, 0.44, wave);
    half strand = 1.0h - smoothstep(0.022, 0.105, abs(separation));

    float flow = smoothstep(0.40, 0.91, phase);
    float2 trails = float2(p.x * 0.76 + p.y * 0.37, p.y * 2.65 - 3.8 * flow);
    half pockets = smoothstep(0.44, 0.77, DuneSwashNoise(trails) * 0.59 + DuneSwashNoise(trails * 2.8) * 0.41);
    half lace = smoothstep(0.24, 0.54, DuneSwashNoise(trails * 1.38 + 6.7));
    half retreat = smoothstep(0.42, 0.62, phase) * (1.0h - smoothstep(0.73, 0.94, phase));
    half remnant = retreat * pockets * smoothstep(-0.03, 0.10, heightFromTide)
        * (1.0h - smoothstep(0.23, 0.48, heightFromTide)) * (1.0h - strand * 0.50h);
    half foam = strand * lace * smoothstep(0.13, 0.50, wave) * (1.0h - retreat * 0.39h) + remnant * 0.64h;
    return half2(film, saturate(foam));
}

#endif
