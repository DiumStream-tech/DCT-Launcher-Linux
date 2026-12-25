//! There is no Linux file in the releases yet, so the launcher never offers to replace itself.
use crate::common::{Res, user};
use crate::lang::t;
use std::path::Path;

pub const DONE: &str = "--updated";
pub const POSSIBLE: bool = false;

pub fn start(_: &Path, _: &[String]) -> Res<()> {
    user(t("This build can't update itself."))
}

pub fn handle(_: &[String]) -> bool {
    false
}
