fn main() {
    // Embed the app icon into the Windows executable (shown in Explorer / taskbar).
    #[cfg(target_os = "windows")]
    {
        let mut res = winres::WindowsResource::new();
        res.set_icon("icon.ico");
        let _ = res.compile(); // ignore failure (e.g. missing rc.exe); window icon still set at runtime
    }
}
