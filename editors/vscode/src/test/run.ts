import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { runTests } from '@vscode/test-electron';

// Opens a small project in a downloaded VS Code with this extension, and runs suite.ts there.
// FUSE_PREVIEW_COMMAND (JSON, e.g. '["dotnet", "/path/fuse-preview.dll"]') sets fusePreview.command.
async function main(): Promise<void> {
    const project = fs.mkdtempSync(path.join(os.tmpdir(), 'fuse-preview-vscode-'));
    try {
        fs.writeFileSync(path.join(project, 'App.unoproj'), '{ "Packages": ["Fuse"], "Includes": ["*"] }');
        fs.writeFileSync(path.join(project, 'MainView.ux'), '<App>\n\t<StackPanel>\n\t\t<Text Value="Hi" />\n\t</StackPanel>\n</App>\n');
        if (process.env.FUSE_PREVIEW_COMMAND) {
            fs.mkdirSync(path.join(project, '.vscode'));
            fs.writeFileSync(path.join(project, '.vscode', 'settings.json'),
                JSON.stringify({ 'fusePreview.command': JSON.parse(process.env.FUSE_PREVIEW_COMMAND) }));
        }

        await runTests({
            extensionDevelopmentPath: path.resolve(__dirname, '../..'),
            extensionTestsPath: path.resolve(__dirname, 'suite'),
            launchArgs: [project, '--disable-extensions'],
        });
    } finally {
        fs.rmSync(project, { recursive: true, force: true });
    }
}

main().catch(e => {
    console.error(e);
    process.exit(1);
});
