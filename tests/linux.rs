//! What only the Linux version does.
#![cfg(target_os = "linux")]
use launcher::app::Core;
use launcher::common::{Env, full, is_inside};
use launcher::mods::safe_path;
use launcher::releases::Web;
use launcher::win;
use std::fs;
use std::path::{Path, PathBuf};

struct Temp(PathBuf);
impl Temp {
    fn new(name: &str) -> Temp {
        let dir = std::env::temp_dir().join(format!("modrack-{name}-{}", std::process::id()));
        fs::create_dir_all(&dir).unwrap();
        Temp(dir)
    }
    fn write(&self, file: &str, text: &str) {
        let file = self.0.join(file);
        fs::create_dir_all(file.parent().unwrap()).unwrap();
        fs::write(file, text).unwrap();
    }
}
impl Drop for Temp {
    fn drop(&mut self) {
        _ = fs::remove_dir_all(&self.0);
    }
}

#[test]
fn a_zip_never_leaves_its_folder() {
    let root = Path::new("/games/mods");
    assert_eq!(full(Path::new("/games/mods/../x/./y")), Path::new("/games/x/y"));
    assert!(!is_inside(Path::new("/games/mods/../mods2/x"), root));
    for bad in ["../x", "a/../../x", r"..\x", r"a\..\..\x", r"C:\x", "a/C:/x", "/etc/passwd", ".."] {
        assert!(safe_path(root, bad).is_err(), "{bad}");
    }
    assert_eq!(safe_path(root, r"Scripts\main.lua").unwrap(), root.join("Scripts/main.lua"));
    assert_eq!(safe_path(root, "a/../b.lua").unwrap(), root.join("b.lua"));
}

#[test]
fn saves_come_from_the_proton_folder_of_the_chosen_game() {
    let t = Temp::new("saves");
    let mut env = Env::new(t.0.join("data"), t.0.join("docs"), t.0.join("none"));
    env.proton_saves = Some(t.0.join("none").into());
    for lib in ["one", "two"] {
        t.write(&format!("{lib}/steamapps/common/DataCenter Tycoon/AITycoon/Binaries/Win64/AITycoon-Win64-Shipping.exe"), "fake");
        t.write(&format!("{lib}/steamapps/compatdata/5458740/pfx/drive_c/users/steamuser/AppData/Local/AITycoon/Saved/SaveGames/{lib}.sav"), lib);
    }
    let game = |lib: &str| t.0.join(lib).join("steamapps/common/DataCenter Tycoon");
    let core = Core::new(env, Web::new(), Some(game("one")), None, vec![]);
    assert!(core.env.saves().join("one.sav").is_file());
    core.choose_folder(&game("two")).unwrap();
    core.backup().unwrap();
    assert_eq!(core.backups.list().unwrap()[0].saves[0].0, "two.sav");
}

#[test]
fn sees_the_launch_option_of_the_game() {
    let t = Temp::new("option");
    let steam = [t.0.clone()];
    let config = |game: &str, other: &str| {
        t.write("userdata/123/config/localconfig.vdf", &format!(
            "\"UserLocalConfigStore\"\n{{\n\t\"apps\"\n\t{{\n\t\t\"5458740\"\n\t\t{{\n\t\t\t\"cloud\"\n\t\t\t{{\n\t\t\t\t\"x\"\t\t\"1\"\n\t\t\t}}\n{game}\t\t}}\n\t\t\"10\"\n\t\t{{\n{other}\t\t}}\n\t}}\n}}\n"
        ));
        win::launch_option_missing(&steam)
    };
    let line = |option: &str| format!("\t\t\t\"LaunchOptions\"\t\t\"{}\"\n", option.replace('"', "\\\""));
    assert!(win::launch_option_missing(&steam), "no Steam account");
    assert!(config("", ""));
    assert!(config("", &line(win::LAUNCH_OPTION)), "set for another game");
    assert!(config(&line("-novid"), ""));
    assert!(!config(&line(win::LAUNCH_OPTION), ""));
    assert!(!config(&line(r#"MANGOHUD=1 WINEDLLOVERRIDES="dwmapi=n,b" %command% -dx11"#), ""));
}

#[test]
fn dates_and_numbers_of_the_languages() {
    let day = chrono::NaiveDate::from_ymd_opt(2026, 3, 5).unwrap();
    assert_eq!(["en-GB", "de", "ja"].map(|l| win::date(l, "", day)), ["5 March 2026", "5. März 2026", "2026年3月5日"]);
    assert_eq!(win::separators("de"), (",".into(), ".".into()));
}
