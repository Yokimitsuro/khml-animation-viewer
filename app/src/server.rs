//! Serves the built-in pages and the extracted models to the window, on localhost only.

use std::fs::File;
use std::net::TcpListener;
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::thread;

use tiny_http::{Header, Method, Request, Response, Server};

macro_rules! pages {
    ($($path:literal),* $(,)?) => { &[$(($path, include_bytes!(concat!("../../web/", $path)) as &[u8])),*] };
}

const PAGES: &[(&str, &[u8])] = pages![
    "index.html",
    "favicon.png",
    "css/viewer.css",
    "js/data.js",
    "js/host.js",
    "js/main.js",
    "js/setup.js",
    "js/store.js",
    "js/viewer.js",
    "vendor/three/three.module.min.js",
    "vendor/three/addons/controls/OrbitControls.js",
    "vendor/three/addons/exporters/GLTFExporter.js",
    "vendor/three/addons/loaders/GLTFLoader.js",
    "vendor/three/addons/utils/BufferGeometryUtils.js",
    "vendor/three/addons/utils/TextureUtils.js",
];

fn mime_for(path: &str) -> &'static str {
    match path.rsplit('.').next() {
        Some("html") => "text/html; charset=utf-8",
        Some("js") => "text/javascript; charset=utf-8",
        Some("css") => "text/css; charset=utf-8",
        Some("json") => "application/json",
        Some("glb") => "model/gltf-binary",
        Some("png") => "image/png",
        _ => "application/octet-stream",
    }
}

/// The only files served from disk: the two indexes and `anims/<name>.glb`.
fn model_file(models: &Path, path: &str) -> Option<PathBuf> {
    if matches!(path, "anim_manifest.json" | "anim_db.json") {
        return Some(models.join(path));
    }
    let name = path.strip_prefix("anims/")?.strip_suffix(".glb")?;
    let plain = !name.is_empty() && name.bytes().all(|c| c.is_ascii_alphanumeric() || matches!(c, b'_' | b'-'));
    plain.then(|| models.join(path))
}

fn header(name: &str, value: &str) -> Header {
    Header::from_bytes(name, value).expect("valid header")
}

fn handle(req: Request, models: &Path, host: &str) {
    // Reject other Host names, so a web page cannot reach us through DNS rebinding.
    let host_ok = req.headers().iter().any(|h| h.field.equiv("Host") && h.value.as_str() == host);
    if !host_ok || *req.method() != Method::Get {
        let _ = req.respond(Response::empty(403));
        return;
    }
    let path = req.url().split(['?', '#']).next().unwrap_or_default().trim_start_matches('/').to_owned();
    let path = if path.is_empty() { "index.html" } else { &path };
    let headers = [header("Content-Type", mime_for(path)), header("Cache-Control", "no-store")];

    let _ = if let Some((_, body)) = PAGES.iter().find(|(name, _)| *name == path) {
        req.respond(headers.into_iter().fold(Response::from_data(*body), Response::with_header))
    } else if let Some(file) = model_file(models, path).and_then(|p| File::open(p).ok()) {
        req.respond(headers.into_iter().fold(Response::from_file(file), Response::with_header))
    } else {
        req.respond(Response::empty(404))
    };
}

/// Starts the server and returns its port.
pub fn start(models: PathBuf) -> u16 {
    let listener = TcpListener::bind("127.0.0.1:0").expect("bind localhost");
    let port = listener.local_addr().expect("local address").port();
    let server = Arc::new(Server::from_listener(listener, None).expect("http server"));
    let host = format!("127.0.0.1:{port}");
    // a few workers, so a large model does not hold up everything else
    for _ in 0..3 {
        let (server, models, host) = (server.clone(), models.clone(), host.clone());
        thread::spawn(move || {
            while let Ok(req) = server.recv() {
                handle(req, &models, &host);
            }
        });
    }
    port
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn only_models_are_served_from_disk() {
        let root = Path::new("models");
        assert_eq!(model_file(root, "anims/enemy_e0001.glb"), Some(root.join("anims/enemy_e0001.glb")));
        assert_eq!(model_file(root, "anim_manifest.json"), Some(root.join("anim_manifest.json")));
        for bad in [
            "../state.json", "state.json", "C:/Windows/win.ini", "anims/../../state.json", "anims/..\\x.glb",
            "anims/C:x.glb", "anims/sub/x.glb", "anims/.glb", "anims/x.txt", "\\\\host\\share\\x.glb",
        ] {
            assert_eq!(model_file(root, bad), None, "{bad} must be refused");
        }
    }

    #[test]
    fn every_page_a_script_imports_is_built_in() {
        for (name, body) in PAGES.iter().filter(|(name, _)| name.ends_with(".js") && !name.contains("vendor/three/three.")) {
            let folder = Path::new(name).parent().unwrap();
            for line in std::str::from_utf8(body).unwrap().lines() {
                let Some(target) = line.split("from '").nth(1).and_then(|t| t.split('\'').next()) else { continue };
                if !target.starts_with('.') { continue; }
                let mut path = folder.to_path_buf();
                for part in target.split('/') {
                    match part { "." => {} ".." => { path.pop(); } other => path.push(other) }
                }
                let path = path.to_string_lossy().replace('\\', "/");
                assert!(PAGES.iter().any(|(n, _)| *n == path), "{name} imports {path}, which is not built in");
            }
        }
    }
}
