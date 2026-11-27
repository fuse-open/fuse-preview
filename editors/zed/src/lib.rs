use zed_extension_api::{self as zed, settings::LspSettings, LanguageServerId, Result};

// Starts 'fuse-preview lsp', which has a running preview outline the element under the cursor.
struct FusePreview;

impl zed::Extension for FusePreview {
    fn new() -> Self {
        FusePreview
    }

    fn language_server_command(
        &mut self,
        _id: &LanguageServerId,
        worktree: &zed::Worktree,
    ) -> Result<zed::Command> {
        // "lsp": { "fuse-preview": { "binary": { "path": ..., "arguments": [...] } } } in the
        // settings runs another fuse-preview, e.g. one built from source.
        let binary = LspSettings::for_worktree("fuse-preview", worktree)
            .ok()
            .and_then(|settings| settings.binary);
        if let Some(path) = binary.as_ref().and_then(|b| b.path.clone()) {
            return Ok(zed::Command {
                command: path,
                args: binary
                    .and_then(|b| b.arguments)
                    .unwrap_or_else(|| vec!["lsp".into()]),
                env: Default::default(),
            });
        }

        let path = worktree.which("fuse-preview").ok_or_else(|| {
            "fuse-preview was not found on the PATH; install it with \
             'npm install -g @fuse-open/fuse-preview'"
                .to_string()
        })?;
        Ok(zed::Command {
            command: path,
            args: vec!["lsp".into()],
            env: worktree.shell_env(),
        })
    }
}

zed::register_extension!(FusePreview);
