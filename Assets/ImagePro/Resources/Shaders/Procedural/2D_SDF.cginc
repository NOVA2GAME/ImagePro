#ifndef SDF_2D
#define SDF_2D

float circle(float2 _samplePosition, float _radius){
    return length(_samplePosition) - _radius;
}

float rectangle(float2 _samplePosition, float _width, float _height){
    float2 d = abs(_samplePosition) - float2(_width, _height) / 2.0;
    float sdf = min(max(d.x, d.y), 0.0) + length(max(d, 0.0));
    return sdf;
}

// 来源：https://www.shadertoy.com/view/XdXcRB | MIT 许可证
float ndot(float2 a, float2 b ) { return a.x*b.x - a.y*b.y; }
float sdRhombus(float2 p, float2 b) {
    float2 q = abs(p);
    float h = clamp((-2.0*ndot(q,b)+ndot(b,b))/dot(b,b),-1.0,1.0);
    float d = length( q - 0.5*b*float2(1.0-h,1.0+h) );
    return d * sign( q.x*b.y + q.y*b.x - b.x*b.y );
}
// 来源代码结束

float sampleSdf(float _sdf, float _offset){
    float sdf = saturate(-_sdf * _offset);
    return sdf;
}

float sampleSdfStrip(float _sdf, float _stripWidth, float _offset){
   
    float l = (_stripWidth+1.0/_offset)/2.0;
	return saturate((l-distance(-_sdf,l))*_offset);
}

float sdfDifference(float _a, float _b)
{
    return max(_a, -_b);
}

float map(float val, float low1, float high1, float low2, float high2){
    return low2 + (val - low1) * (high2 - low2) / (high1 - low1);
}

#endif
