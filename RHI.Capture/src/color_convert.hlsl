// Four luma samples and one centred chroma pair per thread.
Texture2D<float4> frame : register(t0);
SamplerState linearClamp : register(s0);
RWTexture2D<uint> luma : register(u0);
RWTexture2D<uint2> chroma : register(u1);
cbuffer Config : register(b0) { uint2 extent; uint hdr; uint tone; float4 uvRect; uint fullRange; uint3 _pad; };
float3 convertPixel(uint2 p) {
    float2 uv = uvRect.xy + ((float2(p) + 0.5) / extent) * uvRect.zw;
    float3 rgb = frame.SampleLevel(linearClamp, uv, 0).rgb;
    if (hdr) {
        float3 wide = mul(float3x3(0.6274040,0.3292820,0.0433136,
            0.0690970,0.9195400,0.0113612,0.0163916,0.0880132,0.8955950),rgb);
        float3 y = pow(saturate(wide*0.008),0.1593017578125);
        rgb = pow((0.8359375+18.8515625*y)/(1+18.6875*y),78.84375);
    } else if (tone) {
        float3 x = saturate(rgb);
        if (tone == 1) {
            x = max(rgb,0)*0.4;
            x = saturate((x*(2.51*x+0.03))/(x*(2.43*x+0.59)+0.14));
        }
        rgb = (x <= 0.0031308) ? x*12.92 : 1.055*pow(x,1.0/2.4)-0.055;
    }
    float3 k = hdr ? float3(0.2627,0.6780,0.0593) : float3(0.2126,0.7152,0.0722);
    float y0 = dot(k,rgb);
    return float3(y0,(rgb.br-y0)/(2*(1-k.br)));
}
[numthreads(8,8,1)]
void main(uint3 tid : SV_DispatchThreadID) {
    uint2 p = tid.xy*2;
    if(any(p>=extent)) return;
    float2 uv=0;
    [unroll] for(uint i=0;i<4;++i) {
        uint2 q=p+uint2(i%2,i/2);
        float3 v=convertPixel(q);
        if (fullRange)
            luma[q]=hdr ? (uint)round(saturate(v.x)*1023.0)<<6 : (uint)round(saturate(v.x)*255.0);
        else
            luma[q]=hdr ? (uint)round(64+876*v.x)<<6 : (uint)round(16+219*v.x);
        uv+=v.yz*0.25;
    }
    if (fullRange)
        chroma[tid.xy]=hdr ? (uint2)clamp(round(512.0+1022.0*uv),0.0,1023.0)<<6 : (uint2)clamp(round(128.0+254.0*uv),0.0,255.0);
    else
        chroma[tid.xy]=hdr ? (uint2)round(512+896*uv)<<6 : (uint2)round(128+224*uv);
}
