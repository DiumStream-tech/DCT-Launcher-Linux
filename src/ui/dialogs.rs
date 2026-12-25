//! Everything that is asked or shown on top of the page.
use super::look::*;
use super::words::*;
use super::{App, Then};
use crate::app::{From, Needs};
use crate::common::Res;
use crate::lang::{t, tf};
use crate::profiles::{MAX_NAME, ProfileChange};
use crate::releases::Release;
use eframe::egui::{self, Color32, Frame, Id, Key, Margin, Modal, Role, ScrollArea, Sense, Stroke, StrokeKind, Ui, WidgetInfo, vec2};
use std::time::{Duration, Instant};

pub struct Ask {
    title: String,
    texts: Vec<String>,
    yes: String,
    no: String,
    on_yes: Then,
    on_no: Option<Then>,
}

impl Ask {
    pub fn new(title: String, texts: Vec<String>, yes: String, no: String, on_yes: impl FnOnce(&mut App) + Send + 'static) -> Ask {
        Ask { title, texts, yes, no, on_yes: Box::new(on_yes), on_no: None }
    }
    /// Does something on "no" too. Escape still only closes the question.
    pub fn or(self, on_no: impl FnOnce(&mut App) + Send + 'static) -> Ask {
        Ask { on_no: Some(Box::new(on_no)), ..self }
    }
}

pub enum Dialog {
    Ask(Ask),
    Needs { from: From, id: String, name: String, needs: Needs },
    /// The name of a new profile (no id), or a new name for one.
    Name { id: Option<String>, title: String, value: String, all_off: bool, error: String, fresh: bool },
    Manage,
    Share { title: String, code: String },
    Code { value: String, error: String, fresh: bool },
    Missing(ProfileChange),
    Run,
    News(Box<Release>),
    Log { only: bool, lines: Vec<String>, next: Instant },
}

impl Dialog {
    pub fn new_profile() -> Dialog {
        Dialog::Name { id: None, title: t("New profile"), value: String::new(), all_off: false, error: String::new(), fresh: true }
    }
    pub fn log() -> Dialog {
        Dialog::Log { only: true, lines: vec![], next: Instant::now() }
    }
    fn width(&self) -> f32 {
        if matches!(self, Dialog::Run | Dialog::Log { .. }) { 900.0 } else { 520.0 }
    }
}

/// What happens to the dialog after this frame.
enum Next {
    Stay,
    Close,
    Do(Then),
}

fn buttons(ui: &mut Ui, inside: impl FnOnce(&mut Ui)) {
    ui.add_space(8.0);
    ui.horizontal_wrapped(inside);
}
fn close_button(ui: &mut Ui, next: &mut Next, text: String) {
    if ui.add(btn(Kind::Outline, text)).clicked() {
        *next = Next::Close;
    }
}
fn error_line(ui: &mut Ui, error: &str) {
    if !error.is_empty() {
        let r = text(ui, error, body(15.0), RED);
        ui.ctx().accesskit_node_builder(r.id, |n| n.set_live(egui::accesskit::Live::Assertive));
    }
}
/// Messages and codes: selectable, on a dark ground.
fn sheet(ui: &mut Ui, id: &str, height: f32, bottom: bool, inside: impl FnOnce(&mut Ui)) {
    Frame::new().fill(RACK).corner_radius(8).inner_margin(Margin::same(12)).show(ui, |ui| {
        ScrollArea::both().id_salt(id).max_height(height).auto_shrink([false, true]).stick_to_bottom(bottom).show(ui, |ui| {
            ui.style_mut().interaction.selectable_labels = true;
            ui.spacing_mut().item_spacing.y = 3.0;
            inside(ui);
        });
    });
}
fn mono(ui: &mut Ui, s: &str, color: Color32) {
    ui.add(egui::Label::new(egui::RichText::new(s).monospace().size(13.0).color(color)).extend());
}

impl App {
    pub(super) fn show_dialog(&mut self, ui: &mut Ui) {
        let Some(mut dialog) = self.dialog.take() else { return };
        let room = ui.content_rect().size() - vec2(60.0, 90.0);
        let id = Id::unique(("dialog", std::mem::discriminant(&dialog)));
        let fill = Frame::new().fill(BG).stroke(Stroke::new(1.0, LINE)).corner_radius(14).inner_margin(Margin::same(20));
        let modal = Modal::new(id).frame(fill).backdrop_color(Color32::from_black_alpha(150)).show(ui.ctx(), |ui| {
            ui.set_width(dialog.width().min(room.x));
            ScrollArea::vertical().max_height(room.y).min_scrolled_height(room.y).show(ui, |ui| {
                ui.spacing_mut().item_spacing.y = 10.0;
                // Room for the frame around the focused button.
                Frame::new().inner_margin(Margin::same(4)).show(ui, |ui| self.dialog_body(ui, &mut dialog)).inner
            }).inner
        });
        let leave = modal.should_close();
        let mut next = modal.inner;
        // A click outside may be a slip while something is typed, so only Escape closes those.
        let typing = matches!(dialog, Dialog::Name { .. } | Dialog::Code { .. });
        if matches!(next, Next::Stay) && !self.busy && if typing { ui.input(|i| i.key_pressed(Key::Escape)) } else { leave } {
            next = Next::Close;
        }
        match next {
            Next::Stay => self.dialog = Some(dialog),
            Next::Close => {}
            Next::Do(work) => work(self),
        }
    }

    fn dialog_body(&mut self, ui: &mut Ui, dialog: &mut Dialog) -> Next {
        let mut next = Next::Stay;
        let s = self.shown();
        match dialog {
            Dialog::Ask(ask) => {
                h2(ui, &ask.title);
                ask.texts.iter().for_each(|x| drop(p(ui, x)));
                buttons(ui, |ui| {
                    if ui.add(btn(Kind::Go, &ask.yes)).clicked() {
                        next = Next::Do(std::mem::replace(&mut ask.on_yes, Box::new(|_| {})));
                    }
                    let no = ui.add(btn(Kind::Outline, &ask.no));
                    if no.clicked() {
                        next = ask.on_no.take().map_or(Next::Close, Next::Do);
                    }
                    // Enter on a question nobody has read yet must not change anything.
                    if ui.memory(|m| m.focused().is_none()) {
                        no.request_focus();
                    }
                });
            }
            Dialog::Needs { from, id, name, needs } => {
                h2(ui, tf("{0} needs other mods", &[name]));
                if !needs.install.is_empty() {
                    p(ui, t("These come with it:"));
                    for (r, update) in &needs.install {
                        let what = if *update { tf("{0}: update to {1}", &[&store_name(r), &r.version]) } else { format!("{} {}", store_name(r), r.version) };
                        bullet(ui, &if r.community { format!("{what} · {}", tf("community mod by {0}", &[&r.author])) } else { what });
                    }
                }
                if !needs.off.is_empty() {
                    p(ui, t("These are turned on:"));
                    needs.off.iter().for_each(|id| bullet(ui, &self.named(id)));
                }
                if !needs.missing.is_empty() {
                    p(ui, tf("These are not on the list. {0} may not work without them:", &[name]));
                    needs.missing.iter().for_each(|(id, v)| bullet(ui, &if v.is_empty() { id.clone() } else { tf("{0}, version {1} or newer", &[id, v]) }));
                }
                if needs.install.iter().any(|(r, _)| r.community) {
                    p(ui, t("Community mods can run their own code on your PC when the game starts. Only install mods from people you trust."));
                }
                let deps: Vec<_> = needs.install.iter().map(|(r, _)| r.id.clone()).collect();
                buttons(ui, |ui| {
                    if ui.add(btn(Kind::Go, if deps.len() + needs.off.len() > 0 { t("Install all") } else { t("Install anyway") })).clicked() {
                        let (from, id, name, off) = (from.clone(), id.clone(), name.clone(), needs.off.clone());
                        next = Next::Do(Box::new(move |app| app.install_now(from, id, name, deps, off)));
                    }
                    close_button(ui, &mut next, t("Cancel"));
                });
            }
            Dialog::Name { id, title, value, all_off, error, fresh } => {
                h2(ui, title.as_str());
                text(ui, t("Name"), bold(15.0), INK);
                let input = ui.add(egui::TextEdit::singleline(value).char_limit(MAX_NAME).hint_text(egui::RichText::new(t("for example Co-op")).color(DIM)).desired_width(f32::INFINITY).margin(Margin::symmetric(10, 8)).background_color(RACK));
                named(ui, &input, &t("Name"));
                if std::mem::take(fresh) {
                    input.request_focus();
                }
                if input.changed() {
                    error.clear();
                }
                let enter = input.lost_focus() && ui.input(|i| i.key_pressed(Key::Enter));
                error_line(ui, error);
                if id.is_none() {
                    text(ui, t("Start with"), bold(15.0), INK);
                    for (value, label, hint) in [(false, t("My current mods"), t("The same mods, order and settings as now")), (true, t("All mods off"), t("Turn on only what you want"))] {
                        let (rect, r) = ui.allocate_exact_size(vec2(ui.available_width(), 56.0), Sense::click());
                        r.widget_info(|| WidgetInfo::selected(Role::RadioButton, true, *all_off == value, &label));
                        let line = if *all_off == value { LIME } else if r.hovered() || r.has_focus() { DIM } else { LINE };
                        ui.painter().rect(rect, 9.0, ROW, Stroke::new(if *all_off == value { 2.0 } else { 1.0 }, line), StrokeKind::Inside);
                        left(ui.painter(), rect.left_center() + vec2(16.0, -10.0), &label, bold(15.0), INK, rect.width() - 32.0);
                        left(ui.painter(), rect.left_center() + vec2(16.0, 11.0), &hint, body(14.0), DIM, rect.width() - 32.0);
                        if r.clicked() {
                            *all_off = value;
                        }
                    }
                    let on = s.mods.iter().filter(|m| m.on);
                    if *all_off && on.clone().any(|m| m.in_saves()) {
                        let mut texts = saves_lose(on);
                        texts.push(t("Your saves are backed up first."));
                        text(ui, texts.join(" "), body(15.0), AMBER);
                    }
                    let kept = if s.profiles.is_some() { String::new() } else { tf("What you use now is kept as the profile {0}.", &[&t("Default")]) };
                    p(ui, join([t("A profile remembers which mods are on, their order and their settings. Changes always belong to the profile you are using."), kept], " "));
                    p(ui, t("Your saves are the same in all profiles."));
                }
                buttons(ui, |ui| {
                    let yes = if id.is_none() { t("Create profile") } else { t("Save name") };
                    if (ui.add_enabled(!self.busy, btn(Kind::Go, yes)).clicked() || enter) && !self.busy {
                        let (name, off) = (value.clone(), *all_off);
                        match id.clone() {
                            None => self.send(move |core| core.profiles()?.create(&name, off), |app, c| {
                                let text = app.profile_done(&c);
                                app.say(text);
                            }),
                            Some(id) => self.send(move |core| core.profiles()?.rename(&id, &name), |app, name| app.say(tf("Profile renamed to {0}", &[&name]))),
                        }
                    }
                    close_button(ui, &mut next, t("Cancel"));
                });
            }
            Dialog::Manage => {
                h2(ui, t("Profiles"));
                for p in s.profiles.iter().flat_map(|l| &l.all) {
                    let active = s.profiles.as_ref().is_some_and(|l| l.active == p.id);
                    panel(ui, |ui| {
                        ui.horizontal_wrapped(|ui| {
                            text(ui, &p.name, bold(16.0), INK);
                            small(ui, mods_on(p.on));
                            if active {
                                tag_ui(ui, &t("In use"), LIME);
                            }
                        });
                        ui.add_enabled_ui(!self.locked(), |ui| ui.horizontal_wrapped(|ui| {
                            let rename = tf("Rename {0}", &[&p.name]);
                            if ui.add(btn(Kind::Outline, t("Rename")).label(&rename)).clicked() {
                                let (id, value) = (Some(p.id.clone()), p.name.clone());
                                next = Next::Do(Box::new(move |app| app.dialog = Some(Dialog::Name { id, title: rename, value, all_off: false, error: String::new(), fresh: true })));
                            }
                            if !active && ui.add(btn(Kind::Danger, t("Delete")).label(tf("Delete {0}", &[&p.name]))).clicked() {
                                let (id, name) = (p.id.clone(), p.name.clone());
                                let ask = Ask::new(tf("Delete {0}?", &[&p.name]), vec![t("Only this choice of mods and its settings are deleted. Your mods and saves stay.")], t("Delete profile"), t("Cancel"), move |app| {
                                    app.act(move |core| core.profiles()?.delete(&id), move |_, ()| tf("Profile {0} deleted", &[&name]));
                                });
                                next = Next::Do(Box::new(move |app| app.ask(ask)));
                            }
                        }));
                    });
                }
                buttons(ui, |ui| close_button(ui, &mut next, t("Close")));
            }
            Dialog::Share { title, code } => {
                h2(ui, title.as_str());
                p(ui, t("The code is copied. Others paste it under Add a code to get the same mods, order and settings."));
                let r = ui.add(egui::TextEdit::multiline(&mut code.as_str()).desired_width(f32::INFINITY).desired_rows(4).font(egui::FontId::monospace(13.0)).background_color(RACK).margin(Margin::same(10)));
                named(ui, &r, &t("Profile code"));
                small(ui, t("It holds mod names, versions and settings, nothing else about you or your PC."));
                buttons(ui, |ui| close_button(ui, &mut next, t("Close")));
            }
            Dialog::Code { value, error, fresh } => {
                h2(ui, t("Add a profile code"));
                p(ui, t("Paste a code someone shared. It becomes a new profile, so your own mods stay as they are."));
                let input = ui.add(egui::TextEdit::multiline(value).hint_text(egui::RichText::new("MRL1-…").color(DIM)).desired_width(f32::INFINITY).desired_rows(4).font(egui::FontId::monospace(13.0)).background_color(RACK).margin(Margin::same(10)));
                named(ui, &input, &t("Profile code"));
                if std::mem::take(fresh) {
                    input.request_focus();
                }
                if input.changed() {
                    error.clear();
                }
                error_line(ui, error);
                buttons(ui, |ui| {
                    if ui.add_enabled(!self.busy, btn(Kind::Go, t("Add profile"))).clicked() {
                        let code = value.clone();
                        self.send(move |core| core.profiles()?.import(&code), |app, c| {
                            if c.missing.is_empty() {
                                let text = app.profile_done(&c);
                                app.say(text);
                            } else {
                                app.dialog = Some(Dialog::Missing(c));
                            }
                        });
                    }
                    close_button(ui, &mut next, t("Cancel"));
                });
            }
            Dialog::Missing(change) => {
                h2(ui, tf("Profile {0} is active.", &[&change.name]));
                p(ui, t("Some mods of this profile are not installed:"));
                let get: Vec<Release> = change.missing.iter().filter_map(|x| s.store.mods.iter().find(|r| r.id == x.id)).cloned().collect();
                for x in &change.missing {
                    let there = get.iter().any(|r| r.id == x.id);
                    let name = join([self.named(&x.id), x.version.clone().unwrap_or_default()], " ");
                    bullet(ui, &if there { name } else { format!("{name} · {}", t("not on the list")) });
                }
                if get.iter().any(|r| r.community) {
                    p(ui, t("Community mods can run their own code on your PC when the game starts. Only install mods from people you trust."));
                }
                if get.len() < change.missing.len() {
                    small(ui, t("Mods that are not on the list have to be installed from a ZIP."));
                }
                buttons(ui, |ui| {
                    let no = if get.is_empty() { t("Close") } else { t("Not now") };
                    if !get.is_empty() && ui.add(btn(Kind::Go, if get.len() == 1 { t("Install it") } else { tf("Install {0} mods", &[&get.len()]) })).clicked() {
                        next = Next::Do(Box::new(move |app| app.install_missing(get)));
                    }
                    close_button(ui, &mut next, no);
                });
            }
            Dialog::Run => {
                let Some(run) = &s.run else { return Next::Close };
                h2(ui, tf("Last game, {0}", &[&when(run.ended)]));
                if run.crashed {
                    p(ui, t("The game crashed. A mod can be the reason, but it can also have other causes. If it happens again, turn your mods off one after the other to find out."));
                }
                if !run.errors.is_empty() {
                    p(ui, t("An error does not always mean that something is broken in the game. Update the mod first, or send the report to its author."));
                }
                for (i, e) in run.errors.iter().enumerate() {
                    h3(ui, format!("{}: {}", error_name(e), count_errors(e)));
                    sheet(ui, &format!("errors{i}"), 180.0, false, |ui| e.messages.iter().for_each(|m| mono(ui, m, SOFT)));
                }
                small(ui, t("The report holds your mod list, the versions and these errors. Your user name is left out."));
                buttons(ui, |ui| {
                    if ui.add(btn(Kind::Go, t("Copy report"))).clicked() {
                        self.copy_report();
                    }
                    close_button(ui, &mut next, t("Close"));
                });
            }
            Dialog::News(r) => {
                h2(ui, tf("Changelog of {0}", &[&store_name(r)]));
                let have = s.mods.iter().find(|m| m.id == r.id).map(|m| m.version.as_str());
                ScrollArea::vertical().id_salt("news").max_height(420.0).auto_shrink([false, true]).show(ui, |ui| {
                    ui.spacing_mut().item_spacing.y = 8.0;
                    for n in &r.news {
                        ui.horizontal_wrapped(|ui| {
                            text(ui, tf("Version {0}", &[&n.version]), bold(17.0), INK);
                            if n.experimental {
                                tag_ui(ui, &t("Experimental"), AMBER);
                            }
                            if have == Some(&n.version) {
                                tag_ui(ui, &t("Installed"), LIME);
                            }
                            small(ui, released(n.published));
                        });
                        if n.lines.is_empty() {
                            small(ui, tf("The author has not written what changed in {0}.", &[&n.version]));
                        }
                        list(ui, &n.lines);
                        ui.add_space(8.0);
                    }
                });
                buttons(ui, |ui| {
                    close_button(ui, &mut next, t("Close"));
                    if ui.add(btn(Kind::Link, t("View on GitHub"))).clicked() {
                        self.open_page(r);
                    }
                });
            }
            Dialog::Log { only, lines, next: at } => {
                h2(ui, t("Log"));
                if ui.checkbox(only, t("Only show messages from mods")).changed() {
                    *at = Instant::now();
                }
                if Instant::now() >= *at {
                    *at = Instant::now() + Duration::from_millis(1500);
                    let only = *only;
                    self.look(move |core| core.log(only), |app, r| {
                        if let Some(Dialog::Log { lines, .. }) = &mut app.dialog {
                            *lines = r.unwrap_or_else(|e| vec![e.shown()]);
                        }
                    });
                }
                ui.request_repaint_after(*at - Instant::now());
                let room = (ui.content_rect().height() - 330.0).max(160.0);
                sheet(ui, "log", room, true, |ui| {
                    if lines.is_empty() {
                        small(ui, t("The log is empty. It fills when you start the game with mods."));
                    }
                    for l in lines {
                        let low = l.to_lowercase();
                        mono(ui, l, if low.contains("error") || low.contains("warn") { AMBER } else { SOFT });
                    }
                });
                buttons(ui, |ui| close_button(ui, &mut next, t("Close")));
            }
        }
        next
    }

    /// Sends what a dialog holds. A mistake is shown in it, so that nothing typed is lost.
    fn send<T: Send + 'static>(&mut self, work: impl FnOnce(&crate::app::Core) -> Res<T> + Send + 'static, done: impl FnOnce(&mut App, T) + Send + 'static) {
        self.busy = true;
        self.job(work, |app, r| match r {
            Err(e) => {
                app.busy = false;
                if let Some(Dialog::Name { error, fresh, .. } | Dialog::Code { error, fresh, .. }) = &mut app.dialog {
                    (*error, *fresh) = (e.shown(), true);
                }
            }
            Ok(x) => app.load_then(false, move |app| {
                (app.busy, app.dialog) = (false, None);
                done(app, x);
            }),
        });
    }
}
