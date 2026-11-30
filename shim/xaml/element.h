#pragma once
#include "package/package.h"
#include "properties.h"
#include "resources.h"
#include "style.h"
#include "generated/xaml.h"
#include "com/composable.h"
#include "host/host.h"
#include "host/pointer.h"
#include "host/dispatcher.h"
#include "xaml/key.h"
#include "xaml/focus.h"
#include "compat/win10/xaml.h"
#include <wrl.h>
#include <wrl/event.h>
#include <wrl/wrappers/corewrappers.h>
#include <map>
#include <string>
#include <functional>
#include <limits>
#include <cmath>
#include <memory>
#include <cmath>
namespace appx {
// The component root owns its scope and named children; descendants borrow it.
// Excluding the root from the retained map avoids a COM reference cycle.
struct SourceNameScope {
    Microsoft::WRL::WeakRef root;
    std::wstring rootName;
    std::map<std::wstring, Microsoft::WRL::ComPtr<IInspectable>> elements;
};
// Internal namescope bridge used by the XAML loaders: names, the source-XAML
// scope, and the markup's URI that FrameworkElement.BaseUri reports.
MIDL_INTERFACE("B9D4328C-BA3E-4F70-A0E9-E604BB4DB236") INamedElementRegistry : IUnknown {
    virtual HRESULT STDMETHODCALLTYPE RegisterName(HSTRING name, IInspectable * value) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetBaseUri(HSTRING uri) = 0;
    virtual HRESULT STDMETHODCALLTYPE CheckSourceThread() = 0;
    virtual void STDMETHODCALLTYPE SetSourceNameScope(const std::shared_ptr<SourceNameScope>& scope, bool root) = 0;
};
HRESULT MakePanel(IInspectable** value);
HRESULT MakeBackgroundPanel(IInspectable** value);
HRESULT MakeGrid(IInspectable** value);
// A named element of Windows 8 source XAML: the Win10 elements plus text
// entry. S_FALSE with null for element types the shim does not stand in.
HRESULT MakeSourceXamlElement(const wchar_t* tag, IInspectable** value);
HRESULT MakeMediaElement(IInspectable** value, bool audioOnly = false);
HRESULT MakeImage(IInspectable** value);
HRESULT MakeIdentityTransform(ABI::Windows::UI::Xaml::Media::IGeneralTransform** value);
HRESULT QueueElementLoaded(IInspectable* value);
HRESULT DeliverElementLoaded(IInspectable* object);
HRESULT CurrentApplication(ABI::Windows::UI::Xaml::IApplication** value);
inline std::map<ABI::Windows::UI::Xaml::IFrameworkElement*, std::function<HRESULT()>>& LoadedCallbacks() {
    // Global windows can release their elements during DLL teardown, after
    // function-local statics would have been destroyed. Keep the registry alive
    // so those elements can still unregister their non-owning callbacks.
    static auto* callbacks = new std::map<ABI::Windows::UI::Xaml::IFrameworkElement*, std::function<HRESULT()>>;
    return *callbacks;
}
inline std::map<ABI::Windows::UI::Xaml::IFrameworkElement*, std::function<HRESULT()>>& SizeCallbacks() {
    static auto* callbacks = new std::map<ABI::Windows::UI::Xaml::IFrameworkElement*, std::function<HRESULT()>>;
    return *callbacks;
}
// Raises SizeChanged on loaded elements whose host-sized layout changed.
HRESULT RaiseElementSizeChanged();
class SizeArgs final : public Microsoft::WRL::RuntimeClass<Microsoft::WRL::RuntimeClassFlags<Microsoft::WRL::WinRt>,
                                                           ABI::Windows::UI::Xaml::ISizeChangedEventArgs,
                                                           ABI::Windows::UI::Xaml::IRoutedEventArgs> {
    InspectableClass(L"Windows.UI.Xaml.SizeChangedEventArgs", BaseTrust);
    Microsoft::WRL::ComPtr<IInspectable> source_;
    ABI::Windows::Foundation::Size previous_, next_;

public:
    SizeArgs(IInspectable* source, ABI::Windows::Foundation::Size previous, ABI::Windows::Foundation::Size next)
        : source_(source), previous_(previous), next_(next) {}
    HRESULT STDMETHODCALLTYPE get_PreviousSize(ABI::Windows::Foundation::Size* value) override {
        if (!value) return E_POINTER;
        *value = previous_;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_NewSize(ABI::Windows::Foundation::Size* value) override {
        if (!value) return E_POINTER;
        *value = next_;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_OriginalSource(IInspectable** value) override {
        if (!value) return E_POINTER;
        return source_.CopyTo(value);
    }
};
class RoutedArgs final : public Microsoft::WRL::RuntimeClass<Microsoft::WRL::RuntimeClassFlags<Microsoft::WRL::WinRt>,
                                                             ABI::Windows::UI::Xaml::IRoutedEventArgs> {
    InspectableClass(L"Windows.UI.Xaml.RoutedEventArgs", BaseTrust);
    Microsoft::WRL::ComPtr<IInspectable> source_;

public:
    explicit RoutedArgs(IInspectable* source) : source_(source) {}
    HRESULT STDMETHODCALLTYPE get_OriginalSource(IInspectable** value) override {
        if (!value) return E_POINTER;
        return source_.CopyTo(value);
    }
};
template <class Derived, class Primary, class... Interfaces>
class Element
    : public Composable<Derived, Primary, ABI::Windows::UI::Xaml::DefaultIFrameworkElement,
                        ABI::Windows::UI::Xaml::DefaultIUIElement, ABI::Windows::UI::Xaml::DefaultIDependencyObject,
                        IPointerTargetProvider, INamedElementRegistry, IGridPlacement, ICanvasPlacement, IXamlKeyTarget,
                        IXamlFocusTarget,
                        Interfaces...> {
    using Base = Composable<Derived, Primary, ABI::Windows::UI::Xaml::DefaultIFrameworkElement,
                            ABI::Windows::UI::Xaml::DefaultIUIElement, ABI::Windows::UI::Xaml::DefaultIDependencyObject,
                            IPointerTargetProvider, INamedElementRegistry, IGridPlacement, ICanvasPlacement,
                            IXamlKeyTarget, IXamlFocusTarget, Interfaces...>;
    XamlKeyEventSource keyDown_, keyUp_;
    Microsoft::WRL::EventSource<ABI::Windows::UI::Xaml::IRoutedEventHandler> loaded_, unloaded_;
    Microsoft::WRL::EventSource<ABI::Windows::UI::Xaml::IRoutedEventHandler> gotFocus_, lostFocus_;
    bool focused_ = false;
    Microsoft::WRL::EventSource<ABI::Windows::UI::Xaml::ISizeChangedEventHandler> resized_;
    Microsoft::WRL::ComPtr<IInspectable> panel_, backgroundPanel_, grid_, media_;
    Microsoft::WRL::ComPtr<ABI::Windows::UI::Xaml::Media::IRectangleGeometry> clip_;
    std::map<std::wstring, Microsoft::WRL::ComPtr<IInspectable>> namedElements_;
    Microsoft::WRL::Wrappers::HString name_, baseUri_;
    std::shared_ptr<SourceNameScope> ownedScope_;
    std::weak_ptr<SourceNameScope> sourceScope_;
    bool sourceLoaded_ = false;
    const DWORD thread_ = GetCurrentThreadId();
    ABI::Windows::UI::Xaml::Visibility visibility_ = ABI::Windows::UI::Xaml::Visibility_Visible;
    ABI::Windows::UI::Xaml::HorizontalAlignment horizontal_ = ABI::Windows::UI::Xaml::HorizontalAlignment_Stretch;
    ABI::Windows::UI::Xaml::VerticalAlignment vertical_ = ABI::Windows::UI::Xaml::VerticalAlignment_Stretch;
    ABI::Windows::UI::Xaml::Thickness margin_{};
    DOUBLE opacity_ = 1;
    boolean hitTestVisible_ = true;
    INT32 placement_[4]{0, 0, 1, 1};
    DOUBLE canvasPosition_[3]{std::numeric_limits<double>::quiet_NaN(), std::numeric_limits<double>::quiet_NaN(), 0};
    Microsoft::WRL::EventSource<ABI::Windows::UI::Xaml::Input::IPointerEventHandler> eventPointerPressed_;
    Microsoft::WRL::EventSource<ABI::Windows::UI::Xaml::Input::IPointerEventHandler> eventPointerMoved_;
    Microsoft::WRL::EventSource<ABI::Windows::UI::Xaml::Input::IPointerEventHandler> eventPointerReleased_;
    Microsoft::WRL::EventSource<ABI::Windows::UI::Xaml::Input::IPointerEventHandler> eventPointerEntered_;
    Microsoft::WRL::EventSource<ABI::Windows::UI::Xaml::Input::IPointerEventHandler> eventPointerExited_;
    Microsoft::WRL::EventSource<ABI::Windows::UI::Xaml::Input::IPointerEventHandler> eventPointerCaptureLost_;
    Microsoft::WRL::EventSource<ABI::Windows::UI::Xaml::Input::IPointerEventHandler> eventPointerCanceled_;
    Microsoft::WRL::EventSource<ABI::Windows::UI::Xaml::Input::IPointerEventHandler> eventPointerWheelChanged_;
    double width_ = 1024, height_ = 768;
    PropertyValues properties_;
    Microsoft::WRL::ComPtr<ABI::Windows::UI::Xaml::IResourceDictionary> resources_;
    Microsoft::WRL::ComPtr<ABI::Windows::UI::Xaml::IStyle> style_;
    bool loadedRaised_ = false;
    ABI::Windows::Foundation::Size laidOut_{0, 0};
    // XAML raises SizeChanged on first layout (from 0x0) and on every later
    // size change; every element here is laid out at the host client size.
    HRESULT RaiseSizeChanged() {
        ABI::Windows::Foundation::Size size{};
        auto hr = get_RenderSize(&size);
        if (FAILED(hr)) return hr;
        if (size.Width == laidOut_.Width && size.Height == laidOut_.Height) return S_OK;
        auto* source = static_cast<ABI::Windows::UI::Xaml::IFrameworkElement*>(this);
        auto args = Microsoft::WRL::Make<SizeArgs>(source, laidOut_, size);
        if (!args) return E_OUTOFMEMORY;
        laidOut_ = size;
        Log("TRACE", "%ls SizeChanged %gx%g", Derived::Name, size.Width, size.Height);
        return resized_.InvokeAll(source, args.Get());
    }

private:
    friend Derived;
    explicit Element(IInspectable* outer) : Base(outer) {
        RegisterPointerTarget(static_cast<ABI::Windows::UI::Xaml::IFrameworkElement*>(this),
                              [this](UINT message, ABI::Windows::UI::Xaml::Input::IPointerRoutedEventArgs* args) {
                                  auto* source = static_cast<ABI::Windows::UI::Xaml::IFrameworkElement*>(this);
                                  if (message == WM_LBUTTONDOWN) eventPointerPressed_.InvokeAll(source, args);
                                  if (message == WM_LBUTTONUP) eventPointerReleased_.InvokeAll(source, args);
                                  if (message == WM_MOUSEMOVE) eventPointerMoved_.InvokeAll(source, args);
                                  if (message == WM_MOUSEWHEEL || message == WM_MOUSEHWHEEL)
                                      eventPointerWheelChanged_.InvokeAll(source, args);
                                  if (message == WM_CAPTURECHANGED) eventPointerCaptureLost_.InvokeAll(source, args);
                              });
        SizeCallbacks()[this] = [this] { return loadedRaised_ ? RaiseSizeChanged() : S_OK; };
        LoadedCallbacks()[this] = [this] {
            if (loadedRaised_) return S_OK;
            loadedRaised_ = true;
            auto hr = RaiseSizeChanged();
            if (FAILED(hr)) return hr;
            auto args = Microsoft::WRL::Make<RoutedArgs>(static_cast<ABI::Windows::UI::Xaml::IFrameworkElement*>(this));
            hr = loaded_.InvokeAll(static_cast<ABI::Windows::UI::Xaml::IFrameworkElement*>(this), args.Get());
            if (FAILED(hr)) return hr;
            // Named elements stand in for the page's XAML children (LoadComponent is a no-op).
            if (grid_) {
                hr = DeliverElementLoaded(grid_.Get());
                if (FAILED(hr)) return hr;
            }
            if (backgroundPanel_) {
                hr = DeliverElementLoaded(backgroundPanel_.Get());
                if (FAILED(hr)) return hr;
            }
            return panel_ ? DeliverElementLoaded(panel_.Get()) : S_OK;
        };
    }

public:
    HRESULT STDMETHODCALLTYPE get_Opacity(DOUBLE* value) override {
        if (!value) return E_POINTER;
        *value = opacity_;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE put_Opacity(DOUBLE value) override {
        if (!std::isfinite(value) || value < 0 || value > 1) return E_INVALIDARG;
        opacity_ = value;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_IsHitTestVisible(boolean* value) override {
        if (!value) return E_POINTER;
        *value = hitTestVisible_;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE put_IsHitTestVisible(boolean value) override {
        hitTestVisible_ = value;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetCanvasPosition(UINT index, DOUBLE* value) override {
        if (!value) return E_POINTER;
        if (index >= 3) return E_INVALIDARG;
        *value = canvasPosition_[index];
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE SetCanvasPosition(UINT index, DOUBLE value) override {
        if (index >= 3) return E_INVALIDARG;
        canvasPosition_[index] = value;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE RaiseKey(boolean released,
                                       ABI::Windows::UI::Xaml::Input::IKeyRoutedEventArgs* args) override {
        auto* source = static_cast<ABI::Windows::UI::Xaml::IFrameworkElement*>(this);
        return released ? keyUp_.Raise(source, args) : keyDown_.Raise(source, args);
    }
    HRESULT STDMETHODCALLTYPE add_KeyDown(ABI::Windows::UI::Xaml::Input::IKeyEventHandler* handler,
                                          EventRegistrationToken* token) override {
        return keyDown_.Add(handler, token);
    }
    HRESULT STDMETHODCALLTYPE remove_KeyDown(EventRegistrationToken token) override { return keyDown_.Remove(token); }
    HRESULT STDMETHODCALLTYPE add_KeyUp(ABI::Windows::UI::Xaml::Input::IKeyEventHandler* handler,
                                        EventRegistrationToken* token) override {
        return keyUp_.Add(handler, token);
    }
    HRESULT STDMETHODCALLTYPE remove_KeyUp(EventRegistrationToken token) override { return keyUp_.Remove(token); }
    HRESULT STDMETHODCALLTYPE RaiseFocus(boolean focused) override {
        if (focused_ == (focused != 0)) return S_OK;
        auto* source = static_cast<ABI::Windows::UI::Xaml::IFrameworkElement*>(this);
        auto args = Microsoft::WRL::Make<RoutedArgs>(source);
        if (!args) return E_OUTOFMEMORY;
        focused_ = focused != 0;
        return (focused_ ? gotFocus_ : lostFocus_).InvokeAll(source, args.Get());
    }
    HRESULT STDMETHODCALLTYPE add_GotFocus(ABI::Windows::UI::Xaml::IRoutedEventHandler* handler,
                                            EventRegistrationToken* token) override {
        return gotFocus_.Add(handler, token);
    }
    HRESULT STDMETHODCALLTYPE remove_GotFocus(EventRegistrationToken token) override { return gotFocus_.Remove(token); }
    HRESULT STDMETHODCALLTYPE add_LostFocus(ABI::Windows::UI::Xaml::IRoutedEventHandler* handler,
                                             EventRegistrationToken* token) override {
        return lostFocus_.Add(handler, token);
    }
    HRESULT STDMETHODCALLTYPE remove_LostFocus(EventRegistrationToken token) override { return lostFocus_.Remove(token); }
    HRESULT STDMETHODCALLTYPE get_Resources(ABI::Windows::UI::Xaml::IResourceDictionary** value) override {
        if (!value) return E_POINTER;
        *value = nullptr;
        auto hr = CheckSourceThread();
        if (SUCCEEDED(hr) && !resources_) hr = MakeResourceDictionary(&resources_);
        return FAILED(hr) ? hr : resources_.CopyTo(value);
    }
    HRESULT STDMETHODCALLTYPE put_Resources(ABI::Windows::UI::Xaml::IResourceDictionary* value) override {
        auto hr = CheckSourceThread();
        if (FAILED(hr)) return hr;
        resources_ = value;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_Style(ABI::Windows::UI::Xaml::IStyle** value) override {
        if (!value) return E_POINTER;
        *value = nullptr;
        auto hr = CheckSourceThread();
        return FAILED(hr) ? hr : style_.CopyTo(value);
    }
    // Style values are applied as local values once; replacing or clearing an
    // applied Style would need value precedence the shim does not model.
    HRESULT STDMETHODCALLTYPE put_Style(ABI::Windows::UI::Xaml::IStyle* value) override {
        auto hr = CheckSourceThread();
        if (FAILED(hr)) return hr;
        Microsoft::WRL::ComPtr<IUnknown> current, next;
        if (style_) style_.As(&current);
        if (value) value->QueryInterface(IID_PPV_ARGS(&next));
        if (current == next) return S_OK;
        if (style_) {
            Log("UNIMPL", "FrameworkElement.Style replacement hr=%08lx", E_NOTIMPL);
            return E_NOTIMPL;
        }
        hr = ApplySourceStyle(value, static_cast<ABI::Windows::UI::Xaml::IFrameworkElement*>(this), Derived::Name);
        if (SUCCEEDED(hr)) style_ = value;
        return hr;
    }
    HRESULT STDMETHODCALLTYPE GetValue(ABI::Windows::UI::Xaml::IDependencyProperty* property,
                                       IInspectable** value) override {
        return properties_.Get(property, value);
    }
    HRESULT STDMETHODCALLTYPE SetValue(ABI::Windows::UI::Xaml::IDependencyProperty* property,
                                       IInspectable* value) override {
        return properties_.Set(this, property, value);
    }
    HRESULT STDMETHODCALLTYPE ClearValue(ABI::Windows::UI::Xaml::IDependencyProperty* property) override {
        return properties_.Set(this, property, nullptr, true);
    }
    HRESULT STDMETHODCALLTYPE ReadLocalValue(ABI::Windows::UI::Xaml::IDependencyProperty* property,
                                             IInspectable** value) override {
        return properties_.Get(property, value, true);
    }
    HRESULT STDMETHODCALLTYPE GetAnimationBaseValue(ABI::Windows::UI::Xaml::IDependencyProperty* property,
                                                    IInspectable** value) override {
        return properties_.Get(property, value);
    }
    HRESULT STDMETHODCALLTYPE GetPlacement(UINT index, INT32* value) override {
        if (!value) return E_POINTER;
        if (index >= 4) return E_INVALIDARG;
        *value = placement_[index];
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE SetPlacement(UINT index, INT32 value) override {
        if (index >= 4 || value < (index < 2 ? 0 : 1)) return E_INVALIDARG;
        placement_[index] = value;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_Dispatcher(ABI::Windows::UI::Core::ICoreDispatcher** value) override {
        return MakeDispatcher(value);
    }
    HRESULT STDMETHODCALLTYPE GetPointerTarget(IInspectable** value) override {
        if (!value) return E_POINTER;
        if (backgroundPanel_) return backgroundPanel_.CopyTo(value);
        return panel_.CopyTo(value);
    }
    // NOLINTNEXTLINE(bugprone-exception-escape): the constructor built both maps; erase() does not throw.
    ~Element() {
        UnregisterPointerTarget(static_cast<ABI::Windows::UI::Xaml::IFrameworkElement*>(this));
        CountElementPointerHandlers(-static_cast<long>(PointerHandlerCount()));
        LoadedCallbacks().erase(this);
        SizeCallbacks().erase(this);
    }

private:
    size_t PointerHandlerCount() const noexcept {
        return eventPointerPressed_.GetSize() + eventPointerMoved_.GetSize() + eventPointerReleased_.GetSize();
    }
    template <typename Change> HRESULT CountPointerHandlers(Change change) {
        const auto before = PointerHandlerCount();
        const auto hr = change();
        CountElementPointerHandlers(static_cast<long>(PointerHandlerCount()) - static_cast<long>(before));
        return hr;
    }

public:
    HRESULT STDMETHODCALLTYPE add_PointerPressed(ABI::Windows::UI::Xaml::Input::IPointerEventHandler* handler,
                                                 EventRegistrationToken* token) override {
        Log("TRACE", "%ls PointerPressed subscribed", Derived::Name);
        return CountPointerHandlers([&] { return eventPointerPressed_.Add(handler, token); });
    }
    HRESULT STDMETHODCALLTYPE remove_PointerPressed(EventRegistrationToken token) override {
        return CountPointerHandlers([&] { return eventPointerPressed_.Remove(token); });
    }
    HRESULT STDMETHODCALLTYPE add_PointerMoved(ABI::Windows::UI::Xaml::Input::IPointerEventHandler* handler,
                                               EventRegistrationToken* token) override {
        Log("TRACE", "%ls PointerMoved subscribed", Derived::Name);
        return CountPointerHandlers([&] { return eventPointerMoved_.Add(handler, token); });
    }
    HRESULT STDMETHODCALLTYPE remove_PointerMoved(EventRegistrationToken token) override {
        return CountPointerHandlers([&] { return eventPointerMoved_.Remove(token); });
    }
    HRESULT STDMETHODCALLTYPE add_PointerReleased(ABI::Windows::UI::Xaml::Input::IPointerEventHandler* handler,
                                                  EventRegistrationToken* token) override {
        Log("TRACE", "%ls PointerReleased subscribed", Derived::Name);
        return CountPointerHandlers([&] { return eventPointerReleased_.Add(handler, token); });
    }
    HRESULT STDMETHODCALLTYPE remove_PointerReleased(EventRegistrationToken token) override {
        return CountPointerHandlers([&] { return eventPointerReleased_.Remove(token); });
    }
    HRESULT STDMETHODCALLTYPE add_PointerEntered(ABI::Windows::UI::Xaml::Input::IPointerEventHandler* handler,
                                                 EventRegistrationToken* token) override {
        return eventPointerEntered_.Add(handler, token);
    }
    HRESULT STDMETHODCALLTYPE remove_PointerEntered(EventRegistrationToken token) override {
        return eventPointerEntered_.Remove(token);
    }
    HRESULT STDMETHODCALLTYPE add_PointerExited(ABI::Windows::UI::Xaml::Input::IPointerEventHandler* handler,
                                                EventRegistrationToken* token) override {
        return eventPointerExited_.Add(handler, token);
    }
    HRESULT STDMETHODCALLTYPE remove_PointerExited(EventRegistrationToken token) override {
        return eventPointerExited_.Remove(token);
    }
    HRESULT STDMETHODCALLTYPE add_PointerCaptureLost(ABI::Windows::UI::Xaml::Input::IPointerEventHandler* handler,
                                                     EventRegistrationToken* token) override {
        return eventPointerCaptureLost_.Add(handler, token);
    }
    HRESULT STDMETHODCALLTYPE remove_PointerCaptureLost(EventRegistrationToken token) override {
        return eventPointerCaptureLost_.Remove(token);
    }
    HRESULT STDMETHODCALLTYPE add_PointerCanceled(ABI::Windows::UI::Xaml::Input::IPointerEventHandler* handler,
                                                  EventRegistrationToken* token) override {
        return eventPointerCanceled_.Add(handler, token);
    }
    HRESULT STDMETHODCALLTYPE remove_PointerCanceled(EventRegistrationToken token) override {
        return eventPointerCanceled_.Remove(token);
    }
    HRESULT STDMETHODCALLTYPE add_PointerWheelChanged(ABI::Windows::UI::Xaml::Input::IPointerEventHandler* handler,
                                                      EventRegistrationToken* token) override {
        return eventPointerWheelChanged_.Add(handler, token);
    }
    HRESULT STDMETHODCALLTYPE remove_PointerWheelChanged(EventRegistrationToken token) override {
        return eventPointerWheelChanged_.Remove(token);
    }
    HRESULT STDMETHODCALLTYPE CapturePointer(ABI::Windows::UI::Xaml::Input::IPointer* pointer,
                                             boolean* result) override {
        return CaptureElementPointer(static_cast<ABI::Windows::UI::Xaml::IFrameworkElement*>(this), pointer, result);
    }
    HRESULT STDMETHODCALLTYPE ReleasePointerCapture(ABI::Windows::UI::Xaml::Input::IPointer* pointer) override {
        if (!pointer) return E_INVALIDARG;
        return ReleaseElementPointer(static_cast<ABI::Windows::UI::Xaml::IFrameworkElement*>(this));
    }
    HRESULT STDMETHODCALLTYPE ReleasePointerCaptures() override {
        return ReleaseElementPointer(static_cast<ABI::Windows::UI::Xaml::IFrameworkElement*>(this));
    }
    HRESULT STDMETHODCALLTYPE get_Clip(ABI::Windows::UI::Xaml::Media::IRectangleGeometry** value) override {
        if (!value) return E_POINTER;
        return clip_.CopyTo(value);
    }
    HRESULT STDMETHODCALLTYPE put_Clip(ABI::Windows::UI::Xaml::Media::IRectangleGeometry* value) override {
        clip_ = value;
        return S_OK;
    }
    // Elements share the host client area's origin (see transform.cpp).
    HRESULT STDMETHODCALLTYPE TransformToVisual(ABI::Windows::UI::Xaml::IUIElement*,
                                                ABI::Windows::UI::Xaml::Media::IGeneralTransform** value) override {
        return MakeIdentityTransform(value);
    }
    HRESULT STDMETHODCALLTYPE get_RenderSize(ABI::Windows::Foundation::Size* value) override {
        if (!value) return E_POINTER;
        double width, height;
        get_ActualWidth(&width);
        get_ActualHeight(&height);
        value->Width = static_cast<float>(width);
        value->Height = static_cast<float>(height);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_ActualWidth(DOUBLE* value) override {
        if (!value) return E_POINTER;
        RECT r{};
        if (HostWindow()) GetClientRect(HostWindow(), &r);
        *value = HostWindow() ? r.right : width_;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_ActualHeight(DOUBLE* value) override {
        if (!value) return E_POINTER;
        RECT r{};
        if (HostWindow()) GetClientRect(HostWindow(), &r);
        *value = HostWindow() ? r.bottom : height_;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_Width(DOUBLE* value) override {
        if (!value) return E_POINTER;
        *value = width_;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE put_Width(DOUBLE value) override {
        width_ = value;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_Height(DOUBLE* value) override {
        if (!value) return E_POINTER;
        *value = height_;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE put_Height(DOUBLE value) override {
        height_ = value;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_HorizontalAlignment(ABI::Windows::UI::Xaml::HorizontalAlignment* value) override {
        if (!value) return E_POINTER;
        *value = {};
        auto hr = CheckSourceThread();
        if (SUCCEEDED(hr)) *value = horizontal_;
        return hr;
    }
    HRESULT STDMETHODCALLTYPE put_HorizontalAlignment(ABI::Windows::UI::Xaml::HorizontalAlignment value) override {
        auto hr = CheckSourceThread();
        if (FAILED(hr)) return hr;
        if (value < ABI::Windows::UI::Xaml::HorizontalAlignment_Left ||
            value > ABI::Windows::UI::Xaml::HorizontalAlignment_Stretch)
            return E_INVALIDARG;
        horizontal_ = value;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_VerticalAlignment(ABI::Windows::UI::Xaml::VerticalAlignment* value) override {
        if (!value) return E_POINTER;
        *value = {};
        auto hr = CheckSourceThread();
        if (SUCCEEDED(hr)) *value = vertical_;
        return hr;
    }
    HRESULT STDMETHODCALLTYPE put_VerticalAlignment(ABI::Windows::UI::Xaml::VerticalAlignment value) override {
        auto hr = CheckSourceThread();
        if (FAILED(hr)) return hr;
        if (value < ABI::Windows::UI::Xaml::VerticalAlignment_Top ||
            value > ABI::Windows::UI::Xaml::VerticalAlignment_Stretch)
            return E_INVALIDARG;
        vertical_ = value;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_Margin(ABI::Windows::UI::Xaml::Thickness* value) override {
        if (!value) return E_POINTER;
        *value = {};
        auto hr = CheckSourceThread();
        if (SUCCEEDED(hr)) *value = margin_;
        return hr;
    }
    HRESULT STDMETHODCALLTYPE put_Margin(ABI::Windows::UI::Xaml::Thickness value) override {
        auto hr = CheckSourceThread();
        if (FAILED(hr)) return hr;
        if (!std::isfinite(value.Left) || !std::isfinite(value.Top) || !std::isfinite(value.Right) ||
            !std::isfinite(value.Bottom))
            return E_INVALIDARG;
        margin_ = value;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_Name(HSTRING* value) override {
        if (!value) return E_POINTER;
        return name_.CopyTo(value);
    }
    HRESULT STDMETHODCALLTYPE put_Name(HSTRING value) override { return name_.Set(value); }
    // The loaded page's URI for it and its markup; elements created in code
    // resolve against the package root.
    HRESULT STDMETHODCALLTYPE get_BaseUri(ABI::Windows::Foundation::IUriRuntimeClass** value) override {
        if (!value) return E_POINTER;
        *value = nullptr;
        Microsoft::WRL::ComPtr<ABI::Windows::Foundation::IUriRuntimeClassFactory> uris;
        auto hr = RoGetActivationFactory(Microsoft::WRL::Wrappers::HStringReference(L"Windows.Foundation.Uri").Get(),
                                         IID_PPV_ARGS(&uris));
        if (FAILED(hr)) return hr;
        return uris->CreateUri(baseUri_.IsValid() ? baseUri_.Get()
                                                  : Microsoft::WRL::Wrappers::HStringReference(L"ms-appx:///").Get(),
                               value);
    }
    HRESULT STDMETHODCALLTYPE SetBaseUri(HSTRING uri) override { return baseUri_.Set(uri); }
    HRESULT STDMETHODCALLTYPE get_Visibility(ABI::Windows::UI::Xaml::Visibility* value) override {
        if (!value) return E_POINTER;
        *value = visibility_;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE put_Visibility(ABI::Windows::UI::Xaml::Visibility value) override {
        if (value != ABI::Windows::UI::Xaml::Visibility_Visible &&
            value != ABI::Windows::UI::Xaml::Visibility_Collapsed)
            return E_INVALIDARG;
        visibility_ = value;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE add_Loaded(ABI::Windows::UI::Xaml::IRoutedEventHandler* handler,
                                         EventRegistrationToken* token) override {
        return loaded_.Add(handler, token);
    }
    HRESULT STDMETHODCALLTYPE remove_Loaded(EventRegistrationToken token) override { return loaded_.Remove(token); }
    HRESULT STDMETHODCALLTYPE add_Unloaded(ABI::Windows::UI::Xaml::IRoutedEventHandler* handler,
                                           EventRegistrationToken* token) override {
        return unloaded_.Add(handler, token);
    }
    HRESULT STDMETHODCALLTYPE remove_Unloaded(EventRegistrationToken token) override { return unloaded_.Remove(token); }
    HRESULT STDMETHODCALLTYPE add_SizeChanged(ABI::Windows::UI::Xaml::ISizeChangedEventHandler* handler,
                                              EventRegistrationToken* token) override {
        return resized_.Add(handler, token);
    }
    HRESULT STDMETHODCALLTYPE remove_SizeChanged(EventRegistrationToken token) override {
        return resized_.Remove(token);
    }
    HRESULT STDMETHODCALLTYPE RegisterName(HSTRING name, IInspectable* value) override {
        if (!value) return E_INVALIDARG;
        namedElements_[WindowsGetStringRawBuffer(name, nullptr)] = value;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE CheckSourceThread() override {
        return GetCurrentThreadId() == thread_ ? S_OK : RPC_E_WRONG_THREAD;
    }
    void STDMETHODCALLTYPE SetSourceNameScope(const std::shared_ptr<SourceNameScope>& scope, bool root) override {
        sourceLoaded_ = true;
        namedElements_.clear();
        ownedScope_ = root ? scope : nullptr;
        sourceScope_ = scope;
    }
    HRESULT STDMETHODCALLTYPE FindName(HSTRING name, IInspectable** value) override {
        if (!value) return E_POINTER;
        *value = nullptr;
        auto hr = CheckSourceThread();
        if (FAILED(hr)) return hr;
        const wchar_t* text = WindowsGetStringRawBuffer(name, nullptr);
        Log("TRACE", "FindName(%ls)", text);
        if (sourceLoaded_) {
            auto scope = sourceScope_.lock();
            if (!scope) return S_OK;
            if (!scope->rootName.empty() && scope->rootName == text) {
                Microsoft::WRL::ComPtr<IInspectable> root;
                auto hr = scope->root.As(&root);
                return FAILED(hr) ? hr : root.CopyTo(value);
            }
            const auto named = scope->elements.find(text);
            return named == scope->elements.end() ? S_OK : named->second.CopyTo(value);
        }
        const auto named = namedElements_.find(text);
        if (named != namedElements_.end()) return named->second.CopyTo(value);
        // Windows 8 DirectX pages use a SwapChainBackgroundPanel under this name.
        if (wcscmp(text, L"SwapChainPanel") == 0 && !CurrentPackage().universal) {
            if (!backgroundPanel_) {
                auto hr = MakeBackgroundPanel(&backgroundPanel_);
                if (FAILED(hr)) return hr;
            }
            return backgroundPanel_.CopyTo(value);
        }
        if (wcscmp(text, L"swapChainPanel") == 0 || wcscmp(text, L"SwapChainPanel") == 0) {
            if (!panel_) {
                auto hr = MakePanel(&panel_);
                if (FAILED(hr)) return hr;
            }
            return panel_.CopyTo(value);
        }
        if (wcscmp(text, L"gridForTextBlocks") == 0) {
            if (!grid_) {
                auto hr = MakeGrid(&grid_);
                if (FAILED(hr)) return hr;
            }
            return grid_.CopyTo(value);
        }
        // MovieMgrPage.InitializeComponent safe_casts this name to MediaElement^.
        if (wcscmp(text, L"mediaElement") == 0) {
            if (!media_) {
                auto hr = MakeMediaElement(&media_);
                if (FAILED(hr)) return hr;
            }
            return media_.CopyTo(value);
        }
        Log("FAIL", "unknown named element %ls", text);
        return S_OK;
    }
};
}
