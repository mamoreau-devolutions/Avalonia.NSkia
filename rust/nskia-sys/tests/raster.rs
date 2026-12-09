//! Draws through the raw bindings on a raster surface over Rust memory.
//!
//! Needs libnskia: linked from `native/out/<rid>` (or `NSKIA_NATIVE_DIR`), or
//! with the `dynamic` feature found by `NSKIA_LIBRARY` or next to the test
//! executable.

use nskia_sys::*;
use std::ptr;

const W: i32 = 64;
const H: i32 = 48;

/// RGBA, premultiplied, unpremultiplied colors (kRGBA_8888 / kPremul).
const RGBA_8888: i32 = 4;
const PREMUL: i32 = 2;

fn surface(pixels: &mut [u8]) -> *mut SkSurface {
    let info = nskia_SkImageInfo {
        colorInfo: nskia_SkColorInfo {
            colorSpace: ptr::null_mut(),
            colorType: RGBA_8888,
            alphaType: PREMUL,
        },
        width: W,
        height: H,
    };
    let s = unsafe {
        nskia_SkSurfaces_WrapPixels__SkImageInfo_void_ptr_size_t_SkSurfaceProps_ptr(
            &info,
            pixels.as_mut_ptr().cast(),
            W as usize * 4,
            ptr::null(),
        )
    };
    assert!(!s.is_null(), "WrapPixels failed");
    s
}

fn pixel(pixels: &[u8], x: i32, y: i32) -> [u8; 4] {
    let i = (y * W + x) as usize * 4;
    pixels[i..i + 4].try_into().unwrap()
}

#[test]
fn draws_into_rust_memory() {
    load().expect("libnskia");
    let mut pixels = vec![0u8; (W * H * 4) as usize];
    unsafe {
        let s = surface(&mut pixels);
        let canvas = nskia_SkSurface_getCanvas(s);
        nskia_SkCanvas_clear__SkColor(canvas, 0xFFFF_FFFF);

        let paint = nskia_SkPaint_new__void();
        nskia_SkPaint_setAntiAlias(paint, 1);
        nskia_SkPaint_setColor__SkColor(paint, 0xFF_E5_39_35);
        let rect = SkRect {
            fLeft: 8.0,
            fTop: 8.0,
            fRight: 40.0,
            fBottom: 32.0,
        };
        nskia_SkCanvas_drawRect(canvas, &rect, paint);

        // A path through the builder.
        let builder = nskia_SkPathBuilder_new__void();
        nskia_SkPathBuilder_moveTo__float_float(builder, 44.0, 4.0);
        nskia_SkPathBuilder_lineTo__float_float(builder, 60.0, 4.0);
        nskia_SkPathBuilder_lineTo__float_float(builder, 60.0, 44.0);
        nskia_SkPathBuilder_close(builder);
        let path = nskia_SkPathBuilder_detach(builder, ptr::null());
        nskia_SkPaint_setColor__SkColor(paint, 0xFF_1E_88_E5);
        nskia_SkCanvas_drawPath(canvas, path, paint);

        nskia_SkPath_delete(path);
        nskia_SkPathBuilder_delete(builder);
        nskia_SkPaint_delete(paint);
        nskia_SkRefCnt_unref(s.cast());
    }
    assert_eq!(pixel(&pixels, 0, 0), [255, 255, 255, 255]);
    assert_eq!(pixel(&pixels, 20, 20), [0xE5, 0x39, 0x35, 255]);
    assert_eq!(pixel(&pixels, 58, 30), [0x1E, 0x88, 0xE5, 255]);
}

#[test]
fn enums_and_structs_match_skia() {
    assert_eq!(enums::SkClipOp::kIntersect, 1);
    assert_eq!(enums::SkBlendMode::kSrcOver, 3);
    assert_eq!(std::mem::size_of::<SkMatrix>(), 40);
    assert_eq!(std::mem::size_of::<nskia_SkPixmap>(), 40);
}
