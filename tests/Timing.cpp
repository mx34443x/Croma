// Synthetic 1080p GPU workload. Never displays a test window. This is not a game benchmark.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d11.h>
#include <d3dcompiler.h>
#include <magnification.h>
#include <wrl/client.h>
#include <cstdio>
#include <cmath>
#include <chrono>
#include <stdexcept>
using Microsoft::WRL::ComPtr;
using Clock = std::chrono::steady_clock;
void check(bool ok){ if (!ok) throw std::runtime_error("test failed"); }
struct Desktop {
    MAGCOLOREFFECT original{}, mild{};
    bool changed=false;
    Desktop(){
        check(MagInitialize());
        check(MagGetFullscreenColorEffect(&original));
        for (int i=0;i<5;i++) for (int j=0;j<5;j++)
            check(original.transform[i][j]==(i==j?1.0f:0.0f));
        mild=original;
        float w[]={.2126f,.7152f,.0722f};
        for(int i=0;i<3;i++) for(int j=0;j<3;j++)
            mild.transform[i][j]=(i==j?1.01f:0.f)-.01f*w[i];
    }
    void set(bool enable){
        MAGCOLOREFFECT now{};
        check(MagGetFullscreenColorEffect(&now));
        if(memcmp(&now,changed?&mild:&original,sizeof(now))!=0) { changed=false; throw std::runtime_error("external filter"); }
        if(changed!=enable) check(MagSetFullscreenColorEffect(enable?&mild:&original));
        changed=enable;
    }
    ~Desktop(){ try{set(false);}catch(...){} MagUninitialize(); }
};

const char* source=R"(
float4 VS(uint v : SV_VertexID):SV_Position {
    return float4(float2((v << 1) & 2, v & 2) * float2(2,-2) + float2(-1,1),0,1);
}
float4 PS(float4 p : SV_Position) : SV_Target {
    float2 uv=p.xy/1080;
    float3 col=float3(uv,0.35);
    [loop] for (int i=0;i<96;i++)
        col=sin(col.yzx+uv.xyx*0.9f+0.001f*i)+col*0.35f;
    return float4(col,1);
})";
ComPtr<ID3DBlob> compile(const char* func, const char* profile){
    ComPtr<ID3DBlob> code,msg;
    auto hr=D3DCompile(source,strlen(source),"Croma",nullptr,nullptr,func,profile,3,0,&code,&msg);
    if(msg) puts((char*)msg->GetBufferPointer());
    check(SUCCEEDED(hr));return code;
}
int main(){
  try{
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> ctx;
    check(SUCCEEDED(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,D3D11_SDK_VERSION,&device,nullptr,&ctx)));
    D3D11_TEXTURE2D_DESC desc={1920,1080,1,1,DXGI_FORMAT_R8G8B8A8_UNORM,{1,0},D3D11_USAGE_DEFAULT,D3D11_BIND_RENDER_TARGET};
    ComPtr<ID3D11Texture2D> texture;
    ComPtr<ID3D11RenderTargetView> view;
    check(SUCCEEDED(device->CreateTexture2D(&desc,nullptr,&texture)));
    check(SUCCEEDED(device->CreateRenderTargetView(texture.Get(),nullptr,&view)));
    auto a=compile("VS","vs_5_0"),b=compile("PS","ps_5_0");
    ComPtr<ID3D11VertexShader> vs;
    ComPtr<ID3D11PixelShader> ps;
    check(SUCCEEDED(device->CreateVertexShader(a->GetBufferPointer(),a->GetBufferSize(),nullptr,&vs)));
    check(SUCCEEDED(device->CreatePixelShader(b->GetBufferPointer(),b->GetBufferSize(),nullptr,&ps)));
    ctx->VSSetShader(vs.Get(),nullptr,0);
    ctx->PSSetShader(ps.Get(),nullptr,0);
    ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    ctx->OMSetRenderTargets(1,view.GetAddressOf(),nullptr);
    D3D11_VIEWPORT viewport={0,0,1920,1080,0,1};
    ctx->RSSetViewports(1,&viewport);
    ComPtr<ID3D11Query> fence;
    D3D11_QUERY_DESC query={D3D11_QUERY_EVENT,0};
    check(SUCCEEDED(device->CreateQuery(&query,&fence)));
    auto bench=[&](){
        auto start=Clock::now();
        double time=0;
        int n=0;
        do{
            for(int i=0;i<48;i++)ctx->Draw(3,0);
            ctx->End(fence.Get());
            ctx->Flush();
            HRESULT hr;
            while((hr=ctx->GetData(fence.Get(),nullptr,0,0))==S_FALSE) SwitchToThread();
            check(SUCCEEDED(hr));
            time=std::chrono::duration<double>(Clock::now()-start).count();
            n+=48;
        }while(time<.65);
        return (time*1000)/n;
    };
    Desktop desktop;
    bench();
    double total[2]{};
    for(int state:{0,1,1,0,1,0,0,1}){
        desktop.set(state!=0);
        Sleep(80);
        double ms=bench();
        total[state]+=ms;
        printf("Filter %s %.4f ms/draw\n", state?"on":"off",ms);
    }
    desktop.set(false);
    desktop.set(false);
    printf("Off %.4f, On %.4f ms/draw. Original verified.\n", total[0]/4,total[1]/4);
  }catch(const std::exception& e){puts(e.what());return 1;}
}

