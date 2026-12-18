//! Runs `khml-extract.exe` and forwards its progress to the page.

use std::fs::{self, File};
use std::io::{BufRead, BufReader, Write};
use std::os::windows::process::CommandExt;
use std::path::{Path, PathBuf};
use std::process::{Child, ChildStdin, Command, Stdio};
use std::thread::{self, JoinHandle};

use serde_json::{json, Value};
use tao::event_loop::EventLoopProxy;

use crate::AppEvent;

const CREATE_NO_WINDOW: u32 = 0x0800_0000;

pub struct Request {
    pub apk: String,
    pub key: String,
    /// Folder with the game's downloaded data; empty to look for it next to the APK.
    pub game: String,
}

/// A running extraction. Dropping it stops the extractor and removes what it had written.
pub struct Job {
    // The extractor quits when this pipe closes, so it can never outlive this program.
    stdin: Option<ChildStdin>,
    reader: Option<JoinHandle<()>>,
}

impl Drop for Job {
    fn drop(&mut self) {
        drop(self.stdin.take());
        if let Some(reader) = self.reader.take() {
            let _ = reader.join();
        }
    }
}

fn partial(models: &Path) -> PathBuf {
    models.with_extension("partial")
}

/// Remove an unfinished extraction from an earlier run.
pub fn discard_leftovers(models: &Path) {
    let _ = fs::remove_dir_all(partial(models));
}

fn spawn(request: &Request, models: &Path, logs: &Path) -> std::io::Result<(Child, ChildStdin)> {
    let program = std::env::current_exe()?.with_file_name("khml-extract.exe");
    let mut command = Command::new(program);
    command.arg("--attached").arg("--apk").arg(&request.apk).arg("--out").arg(models);
    if !request.game.is_empty() {
        command.arg("--game").arg(&request.game);
    }
    let mut child = command
        .creation_flags(CREATE_NO_WINDOW)
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .stderr(File::create(logs.join("extract.log"))?)
        .spawn()?;
    let mut stdin = child.stdin.take().expect("piped stdin");
    writeln!(stdin, "{}", request.key.replace(['\r', '\n'], ""))?;
    Ok((child, stdin))
}

pub fn start(request: Request, models: &Path, logs: &Path, proxy: EventLoopProxy<AppEvent>) -> Option<Job> {
    let tell = move |message: Value| {
        let _ = proxy.send_event(AppEvent::Tell(json!({ "event": "extract", "data": message })));
    };
    let (mut child, stdin) = match spawn(&request, models, logs) {
        Ok(started) => started,
        Err(e) => {
            tell(json!({ "error": format!("Could not start khml-extract.exe, which must be next to this program ({e}).") }));
            return None;
        }
    };
    let models = models.to_path_buf();
    let reader = thread::spawn(move || {
        let mut ended = false;
        for line in BufReader::new(child.stdout.take().expect("piped stdout")).lines().map_while(Result::ok) {
            let Ok(message) = serde_json::from_str::<Value>(&line) else { continue };
            ended |= message["finished"].is_boolean() || message["error"].is_string();
            tell(message);
        }
        let _ = child.wait();
        if !ended {
            discard_leftovers(&models);
            tell(json!({ "error": "The extraction was interrupted." }));
        }
    });
    Some(Job { stdin: Some(stdin), reader: Some(reader) })
}
