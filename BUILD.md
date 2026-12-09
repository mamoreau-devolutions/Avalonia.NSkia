# Building and using NSkia

NSkia gives .NET slim bindings to [Skia](https://skia.org). The bindings are generated:
`NSkia.Generator` reads the Skia C++ headers with CppAst.NET and writes two outputs from one model:

- C++ `extern "C"` thunks, one per bound C++ function, compiled with the prebuilt static Skia
  libraries into one native library (`libnskia.so`, `libnskia.dll`, `libnskia.dylib`, `libnskia.framework`,
  or static libraries on WebAssembly).
- C# that calls the thunks through `LibraryImport`, plus wrapper classes that keep Skia's type names
  (`SkCanvas`, `SkPaint`) and use PascalCase members (`DrawRect`).

C# never calls a mangled C++ symbol. The same managed assembly serves every platform.

| Package | Content |
|---|---|
| `Avalonia.NSkia` | The managed bindings (`net8.0` and `net10.0`, strong-named, trimmable, NativeAOT-compatible). Depends on `Avalonia.NSkia.Native`. |
| `Avalonia.NSkia.Native` | Depends on every `Avalonia.NSkia.Native.<target>` package. |
| `Avalonia.NSkia.Native.linux-x64`, `.linux-arm64` | `libnskia.so`. Needs glibc 2.31 or newer and `libfontconfig.so.1`. |
| `Avalonia.NSkia.Native.win-x64`, `.win-arm64` | `libnskia.dll`. |
| `Avalonia.NSkia.Native.osx-x64`, `.osx-arm64` | `libnskia.dylib`. macOS 11 or newer. |
| `Avalonia.NSkia.Native.android-arm64`, `.android-x64` | `libnskia.so`. API level 24 or newer. |
| `Avalonia.NSkia.Native.ios`, `.tvos` | `libnskia.framework` for devices and simulators. iOS and tvOS 15 or newer. |
| `Avalonia.NSkia.Native.maccatalyst` | `libnskia.framework` (zipped), arm64 and x64. Mac Catalyst 15 or newer. |
| `Avalonia.NSkia.Native.browser-wasm` | Static libraries linked by the `wasm-tools` workload: Emscripten 3.1.56 for `net10.0`, 6.0.3 for `net11.0`. WebAssembly needs `net10.0` or later. |

Each native package has a README with the Skia commit and build, and `THIRD-PARTY-NOTICES.txt` with the
licenses of Skia and its dependencies.

The version is `<milestone>.<rev>.<patch>`. For example, `158.0.0` binds Skia milestone 158.
`bindings/skia.lock.json` records the pinned Skia build: a release of
[AvaloniaUI/skia-builder](https://github.com/AvaloniaUI/skia-builder) (Skia from `google/skia`, built
with Clang 20 against the gcc-11 libstdc++ on Ubuntu 20.04), its Skia commit, and the SHA-256 of each
archive.

## Example

```csharp
using Avalonia.NSkia;

var info = SkImageInfo.MakeN32Premul(256, 256, SkColorSpace.SRGB);
using var surface = SkSurfaces.Raster(info)!;
var canvas = surface.Canvas;
canvas.Clear(SkColor.FromRgb(255, 255, 255));

using var paint = new SkPaint { AntiAlias = true, Color = SkColor.FromRgb(229, 57, 53) };
canvas.DrawCircle(128, 128, 96, paint);

using var font = new SkFont(SkTypeface.Default, 24);
paint.Color = SkColor.FromRgb(255, 255, 255);
canvas.DrawString("NSkia", 90, 136, font, paint);

using var image = surface.MakeImageSnapshot()!;
using var options = new SkPngEncoder.Options();
using var png = SkPngEncoder.Encode(null, image, options)!;
File.WriteAllBytes("out.png", png.ByteSpan);
```

More examples are in `samples/`:

- `samples/Raster`: draws to a raster surface and writes a PNG. It has no windowing dependency.
- `samples/Sdl`: an SDL3 window with `--backend gl|vulkan|graphite`.
- `samples/Gallery*`: Skottie and SVG. `Gallery.Core` draws the pages, with its assets and font embedded. Each head
  shows them on one platform:

  | Head | Platforms | Run |
  |---|---|---|
  | `Gallery` | Linux, Windows, macOS (SDL3, GL) | `dotnet run --project samples/Gallery [-- --headless DIR]` |
  | `Gallery.Android` | Android | `dotnet build samples/Gallery.Android -t:Run` |
  | `Gallery.Apple` | iOS, tvOS, Mac Catalyst | `dotnet build samples/Gallery.Apple -f net10.0-ios -t:Run` (or `-tvos`, `-maccatalyst`) |
  | `Gallery.Browser` | WebAssembly | `dotnet publish samples/Gallery.Browser`, then serve `bin/Release/net10.0/publish/wwwroot` |

  The heads other than `Gallery` need their workload and are not in `NSkia.slnx`. They use the natives in
  `native/out` (`build/NSkia.Native.targets`), so build the targets they run on first.
- `samples/Examples`: the drawing examples of Skia's `docs/examples`, ported to C#. Browse them in a
  window, or write one PNG per example with `--headless DIR [REGEX]`. The test project runs every
  example (`FiddleTests`).

## API shape

- Types keep their Skia names. C++ namespaces map to C# namespaces: `skgpu::graphite` is
  `Avalonia.NSkia.Gpu.Graphite`, `skottie` is `Avalonia.NSkia.Skottie`.
- Methods, fields and enum members are PascalCase: `kFill_Style` becomes `SkPaint.Style.Fill`.
- Accessor pairs become properties: `isAntiAlias`/`setAntiAlias` is `AntiAlias`. When a property
  name clashes with a nested type (`SkPaint::getStyle` and `SkPaint::Style`), the methods stay
  (`GetStyle`, `SetStyle`).
- `sk_sp<T>` and `std::unique_ptr<T>` are hidden. A wrapper that you own releases its object in
  `Dispose`, or in its finalizer if you forget. A `unique_ptr` parameter consumes the wrapper.
- Ref-counted types are never created with `new`. A C++ constructor of a ref-counted type is a static
  `Create(...)` method.
- `SkImageInfo`, `SkColorInfo` and `SkPixmap` are C# structs. `SkColorSpace`, `SkTypeface` and
  `SkFontMgr` wrappers are shared per native object.
- `const char*`, `std::string_view`, `SkString` and `std::string` parameters accept `string`. A
  `(const char*, size_t)` pair also accepts UTF-8 bytes as `ReadOnlySpan<byte>`.
  `SkSpan<T>`, `std::vector<T>` and pointer and count pairs accept spans. A fixed-extent
  `SkSpan<T, N>` takes a span of exactly N elements and throws `ArgumentException` otherwise. Spans of
  wrapper classes (`SkRuntimeEffect.ChildPtr`) are copied into the call.
- Free functions are static methods of the class their header names, without the library prefix:
  `SkColors.ColorSetARGB`, `SkImageInfoFunctions.ColorTypeBytesPerPixel`, `Skcms.Parse`.
- Text APIs that take bytes and an `SkTextEncoding` also take a `string` (`font.MeasureText("NSkia")`).
- Runtime effects: `SkRuntimeEffectBuilder.SetUniform(name, value)` and `SetChild(name, shader)`.
- Arguments that hold spans for one call (`SkGradient`, `SkCanvas::SaveLayerRec`) can also be passed as
  their constructor's parameters: `canvas.SaveLayer(bounds, paint, backdrop, flags)`.
- Operators: `SkPoint`, `SkColor4f` and the other structs have the C++ arithmetic operators.
  Value classes with `operator==` (`SkPaint`, `SkFont`) compare by value with `==` and `Equals`.
  `operator[]` is an indexer (`matrix[SkMatrix.MScaleX]`).
- Structs: `new SkMatrix()` and the other structs with a C++ default constructor get that value;
  `default(SkMatrix)` is all zeros. `SkSamplingOptions` is a struct. `SkMatrix` setters return `void`.
- Pointer returns of numbers and structs are `ref` returns (`ref uint addr = ref bitmap.GetAddr32(x, y)`).
- Pointer parameters that Skia documents as "may be nullptr" are optional (`path.IsRect()`).
- Pointers to Vulkan structs (`VkPhysicalDeviceFeatures2*`) are `nint`.
- PDF documents need JPEG callbacks: `SkPDF.MakeDocument(stream, SkPDF.JPEG.MetadataWithCallbacks())`.
- Callbacks: a C function pointer gets an overload that takes `delegate* unmanaged<...>`. When the
  callback has a context argument, there is also an overload that takes a `TState` and a delegate.
  `std::function` parameters work the same way.
- `std::optional<T>` is `T?`, `std::chrono` durations are `TimeSpan`, and `std::tuple` returns are value
  tuples (`var (image, result) = codec.GetImage()`). Returned `std::vector`, `SkSpan` and `TArray` values
  are arrays; `std::vector<T>*` and `TArray<T>*` result parameters are `out T[]`.
- C unions (`skcms_Curve`) are structs whose members overlap. Members of an anonymous struct inside a
  union are properties of the union.
- Copy assignment is `CopyFrom` on value classes and `Assign` on other classes. `operator()` is
  `Invoke`, unary `*` and `->` are `Get`, and `++` is `Next`.
- Setting a `const char*` field stores a native copy of the string that the wrapper keeps alive.
- Implementing Skia interfaces in C#: derive from `ManagedPropertyObserver`, `ManagedLogger`,
  `ManagedMarkerObserver`, `ManagedResourceProvider`, `ManagedSkDrawable`, `ManagedSkStream`,
  `ManagedSkStreamAsset`, `ManagedSkWStream`, `ManagedSkImageGenerator`, `ManagedSkCodec`,
  `ManagedSkOpenTypeSVGDecoder` or `ManagedImageProvider`, override its methods and pass `Native` to Skia. A method that is not
  overridden runs Skia's implementation, which `base.Method(...)` also calls. Dispose the object when
  Skia no longer needs it. `SkManagedStream` and `SkManagedWStream` adapt a .NET `Stream`.
- Process-wide callbacks without a context (`SkGraphics.SetImageGeneratorFromEncodedDataFactory`,
  `SkTypeface.Register`, `SkCodecs.Decoder` and other function pointer fields) keep their delegate in a
  static slot, one per binding site: setting it again replaces the delegate for every user of that site.
- Graphite draws a raster image only through the recorder's `ImageProvider`; Skia's default provider returns
  none. Pass a `ManagedImageProvider` that uploads (and caches) with `SkImages.TextureFromImage` in
  `RecorderOptions.ImageProvider`.
- Graphite promise images: derive from `PromiseTextureSource` and call `SkImages.PromiseTextureFrom` or
  `PromiseTextureFromYUVA`.
- SVG attributes (`SkSVGNode.Fill`, `FillOpacity`, ...) are nullable: null is unspecified, which
  inherits where the attribute inherits.
- `GrGLInterface.Functions` has a setter per GL entry point that takes a C function pointer.
- The raw thunks are public in `Avalonia.NSkia.Interop.Native`. They have no API compatibility promise.

### Zero allocation

Steady-state drawing allocates nothing on the managed heap. To keep object creation free of
allocations too, use the `…Into` methods. They reuse a wrapper that you own:

```csharp
var shader = new SkShader();                       // an empty wrapper
SkShaders.LinearGradientInto(shader, p0, p1, colors, [], SkTileMode.Clamp);
pathBuilder.DetachInto(path);
```

Methods that allocate say so in their XML documentation and name the alternative.
`tests/NSkia.Tests/AllocationTests.cs` checks the main paths.

### Platforms

Each platform's Skia archive has its own backends and font manager. Thunks for a missing feature are
compiled out (`headerGuards` in `bindings/modules.jsonc`); calling one throws
`EntryPointNotFoundException`.

| Platform | GPU | `SkFontMgr.Default` | Platform APIs |
|---|---|---|---|
| Linux | GL, Vulkan, Graphite (Vulkan) | fontconfig | FontConfigInterface and Android-config font managers |
| Windows | GL (`GrGLInterfaces.MakeWin`), Direct3D 12, Vulkan, Graphite (Vulkan) | DirectWrite | DirectWrite font managers, WIC image generator, XPS documents |
| macOS | GL (`MakeMac`), Metal, Graphite (Metal) | CoreText | CoreText font managers and typefaces, CoreGraphics image generator, CoreText shaper |
| Android | GLES (`MakeEGL`), Vulkan, Graphite (Vulkan) | Android system fonts | Android-config and NDK font managers |
| iOS, tvOS, Mac Catalyst | Metal, Graphite (Metal) | CoreText | CoreText font managers and typefaces, CoreGraphics image generator |
| WebAssembly | WebGL 2 (`MakeWebGL`) | none; create one with `SkFontMgr_New_Custom_Data` | |

`SkFontMgr.CreatePlatform()` makes a new instance of the platform's font manager. Platform handles
(`CTFontRef`, `IDWriteFactory*`, `ID3D12Device*`, `id<MTLDevice>`) are `nint`; Core Foundation and COM
handles set on Skia structs are retained.

The Android natives target API level 24, and an Android app that references them must set
`SupportedOSPlatformVersion` to 24 or later (the build fails otherwise). Skia's `AHardwareBuffer` interop needs API 26 and NDK image
decoding API 30, so those are not in the Android archives. Direct3D 12 is delay-loaded: `libnskia.dll`
loads where Direct3D 12 is missing.

WebAssembly apps must keep `WasmEnableExceptionHandling` at its default (`true`).

### GPU

- Ganesh GL: `GrGLInterface.Create(getProc)` and then `GrDirectContexts.MakeGL(interface)`. You
  supply the `GetProc` (SDL, EGL or GLX). NSkia does not link libGL.
- Ganesh Vulkan and Graphite Vulkan: `VulkanBackendContext.Create(...)` with
  `vkGetInstanceProcAddr` and `vkGetDeviceProcAddr`. Then use `GrDirectContexts.MakeVulkan` or
  `ContextFactory.MakeVulkan`. Set `DeviceFeatures` (or `DeviceFeatures2`) to the features the device
  was created with: Skia uses only enabled features. Without `dualSrcBlend`, Graphite draws LCD text by
  reading the render target, which drops ink at glyph edges on GPUs that shade in parallel. Set
  `VkExtensions` to a `VulkanExtensions` initialized with the enabled instance and device extensions;
  Skia identifies the driver through `VK_KHR_driver_properties` to apply its driver workarounds.
- Ganesh Metal and Graphite Metal: `GrDirectContexts.MakeMetal(device, queue)` or
  `ContextFactory.MakeMetal(device, queue, options)`, with an `id<MTLDevice>` and an
  `id<MTLCommandQueue>` as `nint`. Wrap an `id<MTLTexture>` with `GrBackendRenderTargets.MakeMtl`,
  `GrBackendTextures.MakeMtl` or `BackendTextures.MakeMetal`. Skia retains these objects.
- Objects that can hold GPU resources are not released on the finalizer thread. Their finalizers
  put them in `ReleaseQueue`. The queue is drained in `GrDirectContext.Flush`/`Submit`, in Graphite
  `Context.InsertRecording`/`Submit`, and by `ReleaseQueue.Drain()`. Call these on the thread that
  owns the context.

## Building

You need the .NET 10 SDK, Docker, and the submodule `external/CppAst.NET`. The generator runs on Linux;
other hosts build natives from its `native/generated` output.

```sh
git clone --recursive <repo>
./build.sh GenerateBindings       # run the generator (downloads Skia and the parse sysroot if needed)
./build.sh Native                 # build native/out/<host rid>/libnskia.so, then run NativeChecks
./build.sh Native --rid linux-arm64   # needs qemu binfmt for Docker on an x64 host
dotnet build NSkia.slnx           # the first build also runs the generator
./build.sh Test                   # unit, raster golden, lifetime, allocation and layout tests
./test-headless.sh                # GPU goldens on Mesa llvmpipe and lavapipe
./build.sh Pack                   # artifacts/packages/*.nupkg (needs every target in native/out)
./build.sh WasmSmoke              # run a browser-wasm app from the packages under Node (.NET 11 SDK)
```

`Native --rid <target>` builds the other targets on their host:

| Target | Host | Needs |
|---|---|---|
| `android-arm64`, `android-x64` | Linux | NDK r27 or newer (`--ndk` or `ANDROID_NDK_HOME`), CMake, Ninja |
| `browser-wasm-emscripten-3.1.56`, `-6.0.3` | Linux | CMake, Ninja; the Emscripten packs are downloaded |
| `win-x64`, `win-arm64` | Windows | Visual Studio C++ tools, LLVM (`clang-cl`), CMake, Ninja |
| `osx-x64`, `osx-arm64`, `ios`, `tvos`, `maccatalyst` | macOS | Xcode, CMake, Ninja |

`WasmSmoke` needs the `wasm-tools` and `wasm-tools-net10` workloads of the .NET 11 SDK.

The native build runs in an Ubuntu 20.04 image (`native/docker`) with gcc-11 and the libstdc++
that the Skia archives use. Use `--no-docker` for a host build. Other targets:

| Target | Does |
|---|---|
| `DownloadSkia [--rid]` | Downloads and checks the archive into `external/skia/<tag>/<rid>/`. |
| `Native --skia-dir <path> [--skia-config Debug]` | Builds against a self-built Skia tree (local debugging only). |
| `Native --track-live` | Counts owned objects for the leak tests. |
| `BuildSkiaLocal --skia-dir <path> [--skia-config Debug] [--gn-args ...]` | Builds a Skia checkout with the arguments of the pinned release, with Clang 20 in the build image. A Debug Skia comes only from here. |
| `VerifyDefines` | Compares `bindings/defines.*.rsp` with the `defines.txt` of the pinned archives. |
| `BumpSkia --tag mNNN-xxxxxxxxxx [--skia-releases <repo>]` | Pins another skia-builder release from its `manifest.json`, rewrites the defines, regenerates and prints the coverage difference. |

### Generated code

`src/NSkia/Generated`, `native/generated` and `rust/nskia-sys/src/generated` are not in git. The generator is deterministic: the
same inputs give byte-identical output. A binding hash in the C# and in `libnskia.so` must match;
otherwise the first native call fails with a message that tells you to run `./build.sh Native`.

The generator is controlled by these files:

| File | Content |
|---|---|
| `bindings/modules.jsonc` | The header allowlist of each module, the namespace map, and the preprocessor condition of each header's thunks. |
| `bindings/deny.jsonc` | Declarations that are not bound, and hand-written ones, each with a reason. |
| `bindings/overrides.jsonc` | Renames, nullability, ownership, fast functions, mirror and interned types, property rules. |
| `bindings/defines.*.rsp` | The preprocessor defines of the Linux Skia build (other targets use their archive's `defines.txt`). |
| `bindings/sdk` | Declarations of the Apple and Windows SDK types that platform headers use, for parsing on Linux. The `apple` and `windows` modules parse with them and their platform's defines. |
| `bindings/coverage-baseline.json` | The accepted number of bound declarations per module. |

The generator rejects unknown keys and entries that match nothing. It writes a coverage report to
`artifacts/coverage/coverage.{json,md}`: every public declaration with its state (Bound, Manual,
Denied or Unsupported) and a reason. The build fails if a module binds fewer declarations than the
baseline. To accept a drop, run `./build.sh GenerateBindings --update-baseline` and commit the
baseline.

### Rust

`rust/nskia-sys` holds raw Rust bindings of the same thunks, generated with the C# ones:
`src/generated/<module>.rs` declares each `nskia_*` function, with the C++ declaration it calls
in its documentation. Value structs whose layout is the same on 32 and 64 bits are `#[repr(C)]`
structs, with a compile-time size check. Every other class is an opaque type. Enums are
modules of integer constants. An overload keeps its hash-suffixed name, and gets an alias named
after its parameter types, such as `nskia_SkCanvas_clipPath__SkPath_SkClipOp_bool`.

Ownership follows the C ABI. A returned object is owned by the caller. Release ref-counted
objects with `nskia_SkRefCnt_unref`, `SkData` and `SkColorSpace` with their own `unref`, and other
objects with `nskia_<Class>_delete`. A thunk takes its own reference to an `sk_sp` parameter.

| Feature | Effect |
|---|---|
| `core`, `ganesh`, `graphite`, `vulkan`, `resources`, `shaper`, `skottie`, `svg`, `windows`, `apple` | One per generator module (`core` and `ganesh` by default). |
| `dynamic` | Load `libnskia` at run time with `nskia_sys::load()` instead of linking it, so an application can start without it. `NSKIA_LIBRARY` names the library; otherwise it is looked up beside the executable, then on the system search path. |

`load()` checks that the library was built from the same bindings (the binding hash), in both
modes. Without `dynamic`, `build.rs` links `libnskia` from `NSKIA_NATIVE_DIR`, or from
`native/out/<rid>`.

```sh
./build.sh GenerateBindings Native          # bindings, Rust included, and libnskia
cd rust && cargo test                       # links native/out/<rid>
cargo test --features dynamic               # loads it at run time
```

### Benchmarks

`benchmarks/NSkia.Benchmarks` uses BenchmarkDotNet. `Compare` runs the same scenarios with NSkia and
SkiaSharp; each scenario in `Compare/Scenarios.cs` is written with both libraries side by side.

```sh
B="dotnet run -c Release --project benchmarks/NSkia.Benchmarks --"
$B --filter '*Compare*'           # NSkia against SkiaSharp (SkiaSharp is the baseline)
$B --verify [DIR]                 # both versions of each drawing scenario give the same pixels
$B --quick [REGEX]                # stopwatch timing, for work on a scenario
$B --filter '*ZeroAlloc*'         # the allocation gate of ./build.sh BenchmarkGate
```

To add a scenario, add a `Scenario` to `Scenarios.All` with the NSkia and the SkiaSharp code, and run
`--verify`. BenchmarkDotNet writes its reports to `BenchmarkDotNet.Artifacts/results`.

### Continuous integration and releases

- `Tests` (`.github/workflows/tests.yml`) runs on pushes to `main` and to milestone branches (`m153`, `m158`, ...),
  on pull requests and by hand. One Ubuntu job generates the bindings, builds `libnskia.so`, runs the unit,
  raster and GPU tests on Mesa, and runs the leak tests with a `--track-live` build. Golden mismatches are
  uploaded as `golden-failures`.
- `Release` (`.github/workflows/release.yml`) runs by hand on the branch to release. That branch's
  `bindings/skia.lock.json` pins the Skia build, so each milestone can have its own branch, updated with
  `BumpSkia`. The workflow builds every native target on its runner, runs the Linux tests, packs version
  `<lock major>.<lock minor>.<revision>` (the `revision` input, 0 for the first release of a pinned Skia build) and
  pushes the packages to Release Manager from the `release` environment (`secrets.RELEASE_MANAGER_API_KEY`,
  `vars.RELEASE_MANAGER_UPLOAD_URL`).
- `Verify defines` runs when the lock or the defines change.

`./build.sh Pack --revision N` packs the same version locally.

## License

MIT. Skia is under the BSD 3-Clause license. The test font `tests/NSkia.Tests/Assets/fonts/DejaVuSans.ttf`
is under the Bitstream Vera license (see the file next to it). The ports in `samples/Examples/Fiddles` are
from Skia and under its license (`samples/Examples/LICENSE-skia`).
