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
        // What a preview build writes for editors (UxCatalog), cut down to two types.
        fs.mkdirSync(path.join(project, 'build', 'preview'), { recursive: true });
        fs.writeFileSync(path.join(project, 'build', 'preview', 'ux-catalog.json'), JSON.stringify({
            version: 1,
            types: [
                { name: 'Uno.UX.PropertyObject', kind: 'class' },
                { name: 'Fuse.Controls.StackPanel', base: 'Uno.UX.PropertyObject', kind: 'class', creatable: true, doc: 'Stacks its children.' },
                { name: 'Fuse.Controls.Text', base: 'Uno.UX.PropertyObject', kind: 'class', creatable: true,
                    properties: [{ name: 'Value', type: 'string' }, { name: 'FontSize', type: 'float' }] },
            ],
            attached: [],
        }));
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
