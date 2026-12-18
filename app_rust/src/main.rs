// Kingdom Hearts: Missing Link - Animation Viewer (desktop shell).
// A native window (tao + wry / WebView2) shows the viewer, which is served from the
// folder next to the executable by a small HTTP server bound to localhost only.
#![cfg_attr(all(not(debug_assertions), target_os = "windows"), windows_subsystem = "windows")]

use std::fs;
use std::net::TcpListener;
use std::path::{Component, Path, PathBuf};
use std::thread;

use tao::dpi::LogicalSize;
use tao::event::{Event, WindowEvent};
use tao::event_loop::{ControlFlow, EventLoop};
use tao::window::{Icon, WindowBuilder};
use tiny_http::{Header, Method, Request, Response, Server};
use wry::{WebContext, WebViewBuilder};

const MAX_STATE_BYTES: usize = 4 * 1024 * 1024;

fn mime_for(path: &Path) -> &'static str {
    let ext = path.extension().and_then(|e| e.to_str()).unwrap_or("").to_ascii_lowercase();
    match ext.as_str() {
        "html" => "text/html; charset=utf-8",
        "js" | "mjs" => "text/javascript",
        "css" => "text/css",
        "json" => "application/json",
        "glb" => "model/gltf-binary",
        "gltf" => "model/gltf+json",
        "png" => "image/png",
        "jpg" | "jpeg" => "image/jpeg",
        "wasm" => "application/wasm",
        "svg" => "image/svg+xml",
        _ => "application/octet-stream",
    }
}

/// Walk up from the executable to the folder that holds `anim_viewer.html`.
fn find_data_root() -> Option<PathBuf> {
    let exe = std::env::current_exe().ok()?;
    exe.ancestors().skip(1).take(6).find(|d| d.join("anim_viewer.html").is_file()).map(Path::to_path_buf)
}

/// Where settings live: per user, outside the app folder, so sharing that folder never
/// shares them. `KHML_DATA_DIR` overrides it.
fn settings_dir() -> PathBuf {
    if let Some(dir) = std::env::var_os("KHML_DATA_DIR") {
        return PathBuf::from(dir);
    }
    std::env::var_os("LOCALAPPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(std::env::temp_dir)
        .join("KHML Animation Viewer")
}

/// Map a request path to a file strictly inside `root` (which must be canonical).
fn resolve(root: &Path, url: &str) -> Option<PathBuf> {
    let path = url.split(['?', '#']).next()?.trim_start_matches('/');
    let rel = Path::new(if path.is_empty() { "anim_viewer.html" } else { path });
    // a drive letter, root or ".." would make join() leave the folder
    if !rel.components().all(|c| matches!(c, Component::Normal(_))) {
        return None;
    }
    let file = root.join(rel).canonicalize().ok()?;
    (file.starts_with(root) && file.is_file()).then_some(file)
}

fn header(name: &str, value: &str) -> Header {
    Header::from_bytes(name.as_bytes(), value.as_bytes()).expect("static header")
}

fn handle(req: Request, root: &Path, host: &str) {
    // Reject other Host names, so a web page cannot reach us through DNS rebinding.
    let host_ok = req.headers().iter().any(|h| h.field.equiv("Host") && h.value.as_str() == host);
    if !host_ok || !matches!(req.method(), Method::Get | Method::Head) {
        let _ = req.respond(Response::empty(403));
        return;
    }
    let found = resolve(root, req.url()).and_then(|p| fs::File::open(&p).ok().map(|f| (p, f)));
    let _ = match found {
        Some((path, file)) => req.respond(
            Response::from_file(file)
                .with_header(header("Content-Type", mime_for(&path)))
                .with_header(header("Cache-Control", "no-store")),
        ),
        None => req.respond(Response::empty(404)),
    };
}

fn serve(root: PathBuf) -> u16 {
    let listener = TcpListener::bind("127.0.0.1:0").expect("bind localhost");
    let port = listener.local_addr().expect("local address").port();
    let server = Server::from_listener(listener, None).expect("http server");
    thread::spawn(move || {
        let host = format!("127.0.0.1:{port}");
        for req in server.incoming_requests() {
            handle(req, &root, &host);
        }
    });
    port
}

/// Saved state as JSON text; anything unreadable counts as "no state yet".
fn load_state(file: &Path) -> String {
    fs::read_to_string(file)
        .ok()
        .and_then(|s| serde_json::from_str::<serde_json::Value>(&s).ok())
        .filter(|v| v.is_object())
        .unwrap_or_else(|| serde_json::json!({}))
        .to_string()
}

/// Write to a temporary file first, so a crash never leaves a half-written state.
fn save_state(file: &Path, body: &str) {
    let valid = body.len() <= MAX_STATE_BYTES
        && serde_json::from_str::<serde_json::Value>(body).is_ok_and(|v| v.is_object());
    let tmp = file.with_extension("tmp");
    if valid && fs::write(&tmp, body).is_ok() {
        let _ = fs::rename(&tmp, file);
    }
}

fn main() -> wry::Result<()> {
    let root = find_data_root()
        .and_then(|r| r.canonicalize().ok())
        .expect("anim_viewer.html not found next to the executable");
    let origin = format!("http://127.0.0.1:{}", serve(root));

    let dir = settings_dir();
    let _ = fs::create_dir_all(&dir);
    let state_file = dir.join("state.json");
    let inject = format!("window.__KHML_STATE__ = {};", load_state(&state_file));

    let event_loop = EventLoop::new();
    let icon = Icon::from_rgba(include_bytes!("../icon.rgba").to_vec(), 256, 256).ok();
    let window = WindowBuilder::new()
        .with_title("Kingdom Hearts: Missing Link — Animation Viewer")
        .with_window_icon(icon)
        .with_inner_size(LogicalSize::new(1360.0, 860.0))
        .build(&event_loop)
        .expect("window");

    let mut context = WebContext::new(Some(dir.join("webview")));
    let allowed = origin.clone();
    let _webview = WebViewBuilder::new(&window)
        .with_web_context(&mut context)
        .with_initialization_script(&inject)
        .with_ipc_handler(move |req| {
            if req.uri().to_string().starts_with(&allowed) {
                save_state(&state_file, req.body());
            }
        })
        .with_url(format!("{origin}/anim_viewer.html"))
        .build()?;

    event_loop.run(move |event, _, control_flow| {
        *control_flow = ControlFlow::Wait;
        if let Event::WindowEvent { event: WindowEvent::CloseRequested, .. } = event {
            *control_flow = ControlFlow::Exit;
        }
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn only_files_inside_the_root_are_served() {
        let root = Path::new(env!("CARGO_MANIFEST_DIR")).canonicalize().unwrap();
        assert!(resolve(&root, "/src/main.rs?v=1").is_some());
        for bad in [
            "/C:/Windows/win.ini", "//C:/Windows/win.ini", "/../anim_viewer.html", "/src/../../anim_viewer.html",
            "/..\\anim_viewer.html", "/\\\\localhost\\c$\\Windows\\win.ini", "/src", "/missing.txt",
        ] {
            assert!(resolve(&root, bad).is_none(), "{bad} must be refused");
        }
    }

    #[test]
    fn state_round_trips_and_rejects_garbage() {
        let file = std::env::temp_dir().join(format!("khml_state_test_{}.json", std::process::id()));
        assert_eq!(load_state(&file), "{}");
        save_state(&file, r#"{"unlocked":true}"#);
        save_state(&file, "not json");
        save_state(&file, "[1,2]");
        assert_eq!(load_state(&file), r#"{"unlocked":true}"#);
        fs::remove_file(&file).unwrap();
    }
}
