//! The native half of `voice/TinyAsr.kt`: load a model, write a recording down, free the model.

use std::ffi::{CStr, CString, c_char};
use std::ptr;

use jni::JNIEnv;
use jni::objects::{JByteArray, JClass, JFloatArray, JObject, JString};
use jni::sys::{jlong, jstring};

// The library's C API (include/tinyasr.h), linked in through the `c-api` feature.
use tinyasr as _;

#[repr(C)]
struct Models {
    _private: [u8; 0],
}
#[repr(C)]
struct File {
    _private: [u8; 0],
}

unsafe extern "C" {
    fn tinyasr_load(asr: *const u8, asr_len: usize, vad: *const u8, vad_len: usize, err: *mut c_char, err_len: usize) -> *mut Models;
    fn tinyasr_free(models: *mut Models);
    fn tinyasr_file_new(models: *const Models, lang: *const c_char, beam: u32, err: *mut c_char, err_len: usize) -> *mut File;
    fn tinyasr_file_push(file: *mut File, pcm: *const f32, n: usize);
    fn tinyasr_file_next(file: *mut File) -> *const c_char;
    fn tinyasr_file_finish(file: *mut File);
    fn tinyasr_file_free(file: *mut File);
}

const ERROR_SIZE: usize = 512;

fn message(error: &[c_char; ERROR_SIZE]) -> String {
    // SAFETY: the buffer starts zeroed and the library ends its message with a zero.
    unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy().into_owned()
}

fn fail<T>(env: &mut JNIEnv, message: &str, value: T) -> T {
    if !env.exception_check().unwrap_or(false) {
        let _ = env.throw_new("java/lang/IllegalStateException", message);
    }
    value
}

/// Returns a handle for the other two functions, or throws.
#[unsafe(no_mangle)]
pub extern "system" fn Java_com_sanekxarcs_fixerrors_voice_TinyAsr_load(mut env: JNIEnv, _: JClass, model: JByteArray, vad: JByteArray) -> jlong {
    let (model, vad) = match (env.convert_byte_array(&model), env.convert_byte_array(&vad)) {
        (Ok(model), Ok(vad)) => (model, vad),
        _ => return fail(&mut env, "Could not read the model.", 0),
    };
    let mut error = [0 as c_char; ERROR_SIZE];
    // SAFETY: the buffers outlive the call, which copies them.
    let models = unsafe { tinyasr_load(model.as_ptr(), model.len(), vad.as_ptr(), vad.len(), error.as_mut_ptr(), ERROR_SIZE) };
    if models.is_null() {
        return fail(&mut env, &message(&error), 0);
    }
    models as jlong
}

/// The recording (16 kHz mono) as JSON arrays of words, one array per line.
#[unsafe(no_mangle)]
pub extern "system" fn Java_com_sanekxarcs_fixerrors_voice_TinyAsr_recognize(
    mut env: JNIEnv, _: JClass, models: jlong, samples: JFloatArray, language: JString,
) -> jstring {
    let none = JObject::null().into_raw();
    let length = env.get_array_length(&samples).unwrap_or(0).max(0) as usize;
    let mut pcm = vec![0f32; length];
    if env.get_float_array_region(&samples, 0, &mut pcm).is_err() {
        return fail(&mut env, "Could not read the recording.", none);
    }
    let language: String = match env.get_string(&language) {
        Ok(language) => language.into(),
        Err(_) => return fail(&mut env, "Could not read the language.", none),
    };
    let Ok(language) = CString::new(language) else { return fail(&mut env, "Unknown language.", none) };

    let mut error = [0 as c_char; ERROR_SIZE];
    let mut lines = Vec::new();
    // SAFETY: `models` comes from load() and the Kotlin side does not free it while this runs;
    // each returned string is copied before the file's next call.
    unsafe {
        let file = tinyasr_file_new(models as *const Models, language.as_ptr(), 0, error.as_mut_ptr(), ERROR_SIZE);
        if file.is_null() {
            return fail(&mut env, &message(&error), none);
        }
        let mut drain = || loop {
            let piece = tinyasr_file_next(file);
            if piece == ptr::null() {
                break;
            }
            lines.push(CStr::from_ptr(piece).to_string_lossy().into_owned());
        };
        tinyasr_file_push(file, pcm.as_ptr(), pcm.len());
        drain();
        tinyasr_file_finish(file);
        drain();
        tinyasr_file_free(file);
    }
    match env.new_string(lines.join("\n")) {
        Ok(text) => text.into_raw(),
        Err(_) => fail(&mut env, "Could not return the text.", none),
    }
}

#[unsafe(no_mangle)]
pub extern "system" fn Java_com_sanekxarcs_fixerrors_voice_TinyAsr_free(_: JNIEnv, _: JClass, models: jlong) {
    // SAFETY: the handle comes from load() and Kotlin frees it once.
    unsafe { tinyasr_free(models as *mut Models) }
}
