//! Puts the icon, the name and the version into the exe.
fn main() {
    if std::env::var("CARGO_CFG_TARGET_OS").as_deref() != Ok("windows") {
        return;
    }
    println!("cargo:rerun-if-changed=assets/app.ico");
    let mut r = winresource::WindowsResource::new();
    r.set_icon("assets/app.ico");
    for (name, value) in [("ProductName", "ModRack Launcher"), ("FileDescription", "ModRack Launcher"), ("CompanyName", "MajinBarx"), ("OriginalFilename", "ModRack-Launcher.exe")] {
        r.set(name, value);
    }
    r.compile().expect("the resources of the exe");
}
