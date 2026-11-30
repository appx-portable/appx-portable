// The GeneralTransform UIElement.TransformToVisual returns. Every shim element
// is laid out over the host's client area from its origin, so one element
// maps to another, and to the root, unchanged. Unity's Store player reads the
// SwapChainPanel's position this way before sizing its swap chain; without it
// the size query failed and the swap chain was made 0x0.
#include "element.h"
#include <wrl.h>
using namespace Microsoft::WRL;
using namespace ABI::Windows::Foundation;
using namespace ABI::Windows::UI::Xaml::Media;
namespace appx {
namespace {
class IdentityTransform final : public RuntimeClass<RuntimeClassFlags<WinRt>, IGeneralTransform, FtmBase> {
    InspectableClass(L"Windows.UI.Xaml.Media.MatrixTransform", BaseTrust);

public:
    HRESULT STDMETHODCALLTYPE get_Inverse(IGeneralTransform** value) override {
        if (!value) return E_POINTER;
        *value = this;
        AddRef();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE TransformPoint(Point point, Point* value) override {
        if (!value) return E_POINTER;
        *value = point;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE TryTransform(Point point, Point* value, boolean* transformed) override {
        if (!value || !transformed) return E_POINTER;
        *value = point;
        *transformed = true;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE TransformBounds(Rect rect, Rect* value) override {
        if (!value) return E_POINTER;
        *value = rect;
        return S_OK;
    }
};
}
HRESULT MakeIdentityTransform(IGeneralTransform** value) {
    if (!value) return E_POINTER;
    auto transform = Make<IdentityTransform>();
    return transform ? transform.CopyTo(value) : E_OUTOFMEMORY;
}
}
