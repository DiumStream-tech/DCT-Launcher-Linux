//! Embeds Windows resources and configures the bundled Steamworks runtime on Linux.
fn main() {
    let target = std::env::var("CARGO_CFG_TARGET_OS").unwrap_or_default();
    if target == "linux" {
        println!("cargo:rerun-if-changed=assets/libsteam_api.so");
        println!("cargo:rustc-link-search=native=assets");
        println!("cargo:rustc-link-lib=dylib=steam_api");
        // Development builds find the library in assets; packaged builds place it beside the executable.
        println!("cargo:rustc-link-arg=-Wl,-rpath,$ORIGIN");
        println!("cargo:rustc-link-arg=-Wl,-rpath,$ORIGIN/../../assets");
        return;
    }
    if target != "windows" { return; }
    println!("cargo:rerun-if-changed=assets/app.ico");
    let mut r = winresource::WindowsResource::new();
    r.set_icon("assets/app.ico");
    for (name, value) in [("ProductName", "ModRack Launcher"), ("FileDescription", "ModRack Launcher"), ("CompanyName", "MajinBarx"), ("OriginalFilename", "ModRack-Launcher.exe")] {
        r.set(name, value);
    }
    r.compile().expect("the resources of the exe");
}
