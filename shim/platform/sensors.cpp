// Windows.Devices.Sensors for Wine, which has none of these classes. A PC
// without a sensor gets a null default, which games handle; a missing class
// instead throws in C++/CX callers. Where's My Water asks for the
// accelerometer while making its page, and Unity's Store player for the
// orientation sensor and gyrometer on its main thread: both stopped there.
#include "com/factory.h"
#include "registry.h"
#include <windows.devices.sensors.h>
#include <wrl.h>
using namespace Microsoft::WRL;
using namespace ABI::Windows::Devices::Sensors;
namespace appx {
namespace {
// Each sensor's statics interface has the one GetDefault method.
template <class Statics, class Sensor, const wchar_t* Name> class NoSensorFactory final : public Factory<Statics> {
public:
    NoSensorFactory() : Factory<Statics>(Name) {}
    HRESULT STDMETHODCALLTYPE GetDefault(Sensor** result) override {
        if (!result) return E_POINTER;
        *result = nullptr;
        return S_OK;
    }
};
template <class Statics, class Sensor, const wchar_t* Name> HRESULT MakeNoSensorFactory(IActivationFactory** value) {
    auto factory = Make<NoSensorFactory<Statics, Sensor, Name>>();
    return factory ? factory.CopyTo(value) : E_OUTOFMEMORY;
}
constexpr wchar_t accelerometer[] = L"Windows.Devices.Sensors.Accelerometer";
constexpr wchar_t compass[] = L"Windows.Devices.Sensors.Compass";
constexpr wchar_t gyrometer[] = L"Windows.Devices.Sensors.Gyrometer";
constexpr wchar_t inclinometer[] = L"Windows.Devices.Sensors.Inclinometer";
constexpr wchar_t lightSensor[] = L"Windows.Devices.Sensors.LightSensor";
constexpr wchar_t magnetometer[] = L"Windows.Devices.Sensors.Magnetometer";
constexpr wchar_t orientationSensor[] = L"Windows.Devices.Sensors.OrientationSensor";
constexpr wchar_t simpleOrientationSensor[] = L"Windows.Devices.Sensors.SimpleOrientationSensor";
}
const ShimClass accelerometerClass{
    accelerometer, MakeNoSensorFactory<IAccelerometerStatics, IAccelerometer, accelerometer>, ShimPolicy::FillMissing};
const ShimClass compassClass{compass, MakeNoSensorFactory<ICompassStatics, ICompass, compass>, ShimPolicy::FillMissing};
const ShimClass gyrometerClass{gyrometer, MakeNoSensorFactory<IGyrometerStatics, IGyrometer, gyrometer>,
                               ShimPolicy::FillMissing};
const ShimClass inclinometerClass{inclinometer, MakeNoSensorFactory<IInclinometerStatics, IInclinometer, inclinometer>,
                                  ShimPolicy::FillMissing};
const ShimClass lightSensorClass{lightSensor, MakeNoSensorFactory<ILightSensorStatics, ILightSensor, lightSensor>,
                                 ShimPolicy::FillMissing};
const ShimClass magnetometerClass{magnetometer, MakeNoSensorFactory<IMagnetometerStatics, IMagnetometer, magnetometer>,
                                  ShimPolicy::FillMissing};
const ShimClass orientationSensorClass{
    orientationSensor, MakeNoSensorFactory<IOrientationSensorStatics, IOrientationSensor, orientationSensor>,
    ShimPolicy::FillMissing};
const ShimClass simpleOrientationSensorClass{
    simpleOrientationSensor,
    MakeNoSensorFactory<ISimpleOrientationSensorStatics, ISimpleOrientationSensor, simpleOrientationSensor>,
    ShimPolicy::FillMissing};
}
