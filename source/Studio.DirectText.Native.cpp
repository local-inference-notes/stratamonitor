#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d2d1.h>
#include <dwrite_3.h>
#include <wincodec.h>
#include <wrl/client.h>
#include <cmath>
#include <algorithm>
#include <string>
using Microsoft::WRL::ComPtr;
using namespace D2D1;
static ComPtr<IDWriteFactory> dw;
static ComPtr<IDWriteFontCollection> misans;
static ComPtr<ID2D1Factory> d2d;
static ComPtr<IWICImagingFactory> wic;
static bool initialized = false;
extern "C" __declspec(dllexport) int __stdcall StudioDWriteInit(const wchar_t* directory) {
    if (!initialized) {
        initialized=true;
        if (FAILED(DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED,__uuidof(IDWriteFactory),reinterpret_cast<IUnknown**>(dw.GetAddressOf())))) return 0;
        if (FAILED(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED,d2d.GetAddressOf()))) return 0;
        if (FAILED(CoCreateInstance(CLSID_WICImagingFactory,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(wic.GetAddressOf())))) return 0;
        ComPtr<IDWriteFactory5> f5;
        ComPtr<IDWriteFontSetBuilder1> builder;
        if (directory && SUCCEEDED(dw.As(&f5)) && SUCCEEDED(f5->CreateFontSetBuilder(&builder))) {
            unsigned added=0;
            for (const auto* name : {L"MonitorHanSans-Regular.ttf",L"MonitorHanSans-Medium.ttf",L"MonitorHanSans-Demibold.ttf",L"MonitorHanSans-Bold.ttf"}) {
                std::wstring path=std::wstring(directory)+L"\\"+name;
                ComPtr<IDWriteFontFile> ff;
                if (SUCCEEDED(dw->CreateFontFileReference(path.c_str(),nullptr,&ff)) && SUCCEEDED(builder->AddFontFile(ff.Get()))) ++added;
            }
            ComPtr<IDWriteFontSet> set;
            ComPtr<IDWriteFontCollection1> coll;
            if (added && SUCCEEDED(builder->CreateFontSet(&set)) && SUCCEEDED(f5->CreateFontCollectionFromFontSet(set.Get(),&coll))) misans=coll;
        }
    }
    return dw&&wic&&d2d ? (misans ? 2 : 1) : 0;
}
struct Metrics { float advance, baseline; int width,height,pad; };
static HRESULT Layout(const wchar_t* text, unsigned len, const wchar_t* family, float px, int weight, IDWriteTextLayout** result, Metrics& m) {
    if (!dw || !text || !len || !family) return E_INVALIDARG;
    ComPtr<IDWriteTextFormat> format;
    BOOL exists=FALSE;
    unsigned idx=0;
    IDWriteFontCollection* coll=nullptr;
    if(misans && SUCCEEDED(misans->FindFamilyName(family,&idx,&exists)) && exists) coll=misans.Get();
    HRESULT hr=dw->CreateTextFormat(family,coll,(DWRITE_FONT_WEIGHT)weight,DWRITE_FONT_STYLE_NORMAL,DWRITE_FONT_STRETCH_NORMAL,px,L"zh-CN",&format);
    if(FAILED(hr))return hr;
    format->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
    ComPtr<IDWriteTextLayout> layout;
    hr=dw->CreateTextLayout(text,len,format.Get(),4096.f,100.f,&layout);
    if(FAILED(hr))return hr;
    DWRITE_TEXT_METRICS mt{};
    DWRITE_LINE_METRICS line{};
    DWRITE_OVERHANG_METRICS over{};
    unsigned lineCount=0;
    if(FAILED(hr=layout->GetMetrics(&mt)))return hr;
    if(FAILED(hr=layout->GetLineMetrics(&line,1,&lineCount)))return hr;
    layout->GetOverhangMetrics(&over);
    m.pad=4;
    m.advance=mt.widthIncludingTrailingWhitespace;
    m.baseline=line.baseline;
    m.width=std::max(1,(int)std::ceil(m.advance+std::max(0.f,over.right))+2*m.pad);
    m.height=std::max(1,(int)std::ceil(mt.height+std::max(0.f,over.bottom))+2*m.pad);
    *result=layout.Detach();
    return S_OK;
}
extern "C" __declspec(dllexport) int __stdcall StudioDWriteMeasure(const wchar_t* s,unsigned len,const wchar_t* family,float px,int weight,Metrics* m) {
    ComPtr<IDWriteTextLayout> layout;
    return m?Layout(s,len,family,px,weight,&layout,*m):E_POINTER;
}
extern "C" __declspec(dllexport) int __stdcall StudioDWriteRaster(const wchar_t* s,unsigned len,const wchar_t* family,float px,int weight,unsigned color,int contrast,Metrics* m,void** bytes) {
    if(!m||!bytes||!wic||!d2d)return E_INVALIDARG;
    *bytes=nullptr;
    ComPtr<IDWriteTextLayout> text;
    HRESULT hr=Layout(s,len,family,px,weight,&text,*m);
    if(FAILED(hr))return hr;
    if(m->width>8192||m->height>128)return E_INVALIDARG;
    ComPtr<IWICBitmap> w;
    hr=wic->CreateBitmap(m->width,m->height,GUID_WICPixelFormat32bppPBGRA,WICBitmapCacheOnLoad,&w);
    if(FAILED(hr))return hr;
    ComPtr<ID2D1RenderTarget> rt;
    hr=d2d->CreateWicBitmapRenderTarget(w.Get(),RenderTargetProperties(D2D1_RENDER_TARGET_TYPE_SOFTWARE,
      PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM,D2D1_ALPHA_MODE_PREMULTIPLIED),96,96),&rt);
    if(FAILED(hr))return hr;
    rt->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
    if(contrast) {
        ComPtr<IDWriteFactory1> f1;
        ComPtr<IDWriteRenderingParams1> p;
        if(SUCCEEDED(dw.As(&f1)) && SUCCEEDED(f1->CreateCustomRenderingParams(1.8f,0.55f,0.95f,0.f,
          DWRITE_PIXEL_GEOMETRY_FLAT,DWRITE_RENDERING_MODE_NATURAL_SYMMETRIC,&p)))rt->SetTextRenderingParams(p.Get());
    }
    ComPtr<ID2D1SolidColorBrush> brush;
    hr=rt->CreateSolidColorBrush(ColorF(color&0xffffff,(float)(color>>24)/255.f),&brush);
    if(FAILED(hr))return hr;
    rt->BeginDraw();
    rt->Clear(ColorF(0.f,0.f,0.f,0.f));
    rt->DrawTextLayout(Point2F((FLOAT)m->pad,(FLOAT)m->pad),text.Get(),brush.Get());
    hr=rt->EndDraw();
    if(FAILED(hr))return hr;
    const unsigned stride=m->width*4, size=stride*m->height;
    void* output=CoTaskMemAlloc(size);
    if(!output)return E_OUTOFMEMORY;
    hr=w->CopyPixels(nullptr,stride,size,static_cast<BYTE*>(output));
    if(FAILED(hr)){CoTaskMemFree(output);return hr;}
    *bytes=output;
    return S_OK;
}