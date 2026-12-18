// Kingdom Hearts: Missing Link - Animation Viewer (desktop shell).
//
// A native window (tao + wry / WebView2) shows the viewer. Its pages are compiled into this
// executable; the models come from the user's settings folder, where the extractor that ships
// next to this program writes them. Both reach the page through an HTTP server bound to
// localhost only.
#![cfg_attr(all(not(debug_assertions), target_os = "windows"), windows_subsystem = "windows")]

mod extractor;
mod server;

use std::cell::RefCell;
use std::fs;
use std::path::{Path, PathBuf};
use std::rc::Rc;

use serde_json::{json, Value};
use tao::dpi::LogicalSize;
use tao::event::{Event, WindowEvent};
use tao::event_loop::{ControlFlow, EventLoopBuilder};
use tao::window::{Icon, WindowBuilder};
use wry::{WebContext, WebViewBuilder};

const MAX_STATE_BYTES: usize = 4 * 1024 * 1024;

pub enum AppEvent {
    /// A request from the page.
    Page(Value),
    /// A message for the page.
    Tell(Value),
}

/// Where settings and models live. `KHML_DATA_DIR` overrides it.
fn settings_dir() -> PathBuf {
    if let Some(dir) = std::env::var_os("KHML_DATA_DIR") {
        return PathBuf::from(dir);
    }
    std::env::var_os("LOCALAPPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(std::env::temp_dir)
        .join("KHML Animation Viewer")
}

/// Saved settings as JSON text; anything unreadable counts as "nothing saved yet".
fn load_state(file: &Path) -> String {
    fs::read_to_string(file)
        .ok()
        .and_then(|s| serde_json::from_str::<Value>(&s).ok())
        .filter(Value::is_object)
        .unwrap_or_else(|| json!({}))
        .to_string()
}

/// Write to a temporary file first, so a crash never leaves half-written settings.
fn save_state(file: &Path, state: &Value) {
    let body = state.to_string();
    let tmp = file.with_extension("tmp");
    if state.is_object() && body.len() <= MAX_STATE_BYTES && fs::write(&tmp, body).is_ok() {
        let _ = fs::rename(&tmp, file);
    }
}

fn main() -> wry::Result<()> {
    let dir = settings_dir();
    let _ = fs::create_dir_all(&dir);
    let state_file = dir.join("state.json");
    let models = dir.join("models");
    extractor::discard_leftovers(&models);

    let origin = format!("http://127.0.0.1:{}", server::start(models.clone()));
    let inject = format!("window.__KHML_STATE__ = {};", load_state(&state_file));

    let event_loop = EventLoopBuilder::<AppEvent>::with_user_event().build();
    let proxy = event_loop.create_proxy();
    let icon = Icon::from_rgba(include_bytes!("../icon.rgba").to_vec(), 256, 256).ok();
    let window = WindowBuilder::new()
        .with_title("Kingdom Hearts: Missing Link — Animation Viewer")
        .with_window_icon(icon)
        .with_inner_size(LogicalSize::new(1360.0, 860.0))
        .build(&event_loop)
        .expect("window");

    let mut context = WebContext::new(Some(dir.join("webview")));
    let (allowed, page) = (origin.clone(), proxy.clone());
    let webview = WebViewBuilder::new(&window)
        .with_web_context(&mut context)
        .with_initialization_script(&inject)
        .with_ipc_handler(move |req| {
            if !req.uri().to_string().starts_with(&allowed) {
                return;
            }
            if let Ok(message) = serde_json::from_str(req.body()) {
                let _ = page.send_event(AppEvent::Page(message));
            }
        })
        .with_url(format!("{origin}/"))
        .build()?;

    let job: Rc<RefCell<Option<extractor::Job>>> = Rc::default();
    event_loop.run(move |event, _, control_flow| {
        *control_flow = ControlFlow::Wait;
        match event {
            Event::UserEvent(AppEvent::Tell(message)) => {
                let _ = webview.evaluate_script(&format!("window.__khmlReceive({message})"));
            }
            Event::UserEvent(AppEvent::Page(message)) => {
                let text = |key: &str| message[key].as_str().unwrap_or_default().to_owned();
                let dialog = rfd::FileDialog::new().set_parent(&window);
                match message["cmd"].as_str() {
                    Some("state") => save_state(&state_file, &message["state"]),
                    Some("pickApk") => {
                        let path = dialog.set_title("Select the game APK").add_filter("Android app", &["apk", "xapk"]).pick_file();
                        let _ = proxy.send_event(AppEvent::Tell(json!({ "event": "apk", "path": path })));
                    }
                    Some("pickGame") => {
                        let path = dialog.set_title("Select the folder with the game's downloaded data").pick_folder();
                        let _ = proxy.send_event(AppEvent::Tell(json!({ "event": "game", "path": path })));
                    }
                    Some("extract") => {
                        let request = extractor::Request { apk: text("apk"), key: text("key"), game: text("game") };
                        *job.borrow_mut() = extractor::start(request, &models, &dir, proxy.clone());
                    }
                    Some("cancel") => drop(job.borrow_mut().take()),
                    _ => {}
                }
            }
            Event::WindowEvent { event: WindowEvent::CloseRequested, .. } => {
                drop(job.borrow_mut().take());
                *control_flow = ControlFlow::Exit;
            }
            _ => {}
        }
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn state_round_trips_and_rejects_garbage() {
        let file = std::env::temp_dir().join(format!("khml_state_test_{}.json", std::process::id()));
        assert_eq!(load_state(&file), "{}");
        save_state(&file, &json!({ "labels": { "a": "b" } }));
        save_state(&file, &json!([1, 2]));
        save_state(&file, &Value::Null);
        assert_eq!(load_state(&file), r#"{"labels":{"a":"b"}}"#);
        fs::write(&file, "not json").unwrap();
        assert_eq!(load_state(&file), "{}");
        fs::remove_file(&file).unwrap();
    }
}
