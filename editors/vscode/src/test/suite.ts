import * as assert from 'assert';
import * as path from 'path';
import * as vscode from 'vscode';

// The extension starts 'fuse-preview lsp' for UX files: it answers the highlights VS Code asks
// for at the cursor with the tag name and its closing tag.
export async function run(): Promise<void> {
    const folder = vscode.workspace.workspaceFolders![0].uri.fsPath;
    const document = await vscode.workspace.openTextDocument(path.join(folder, 'MainView.ux'));
    await vscode.window.showTextDocument(document);

    // On 'StackPanel' in line 2; the language server takes a moment to start.
    const position = new vscode.Position(1, 4);
    let highlights: vscode.DocumentHighlight[] | undefined;
    for (let i = 0; i < 60 && !(highlights && highlights.length > 0); ++i) {
        await new Promise(resolve => setTimeout(resolve, 500));
        highlights = await vscode.commands.executeCommand<vscode.DocumentHighlight[]>(
            'vscode.executeDocumentHighlights', document.uri, position);
    }

    assert.ok(highlights && highlights.length === 2, 'expected two highlights, got ' + JSON.stringify(highlights));
    const lines = highlights.map(h => h.range.start.line).sort();
    assert.deepStrictEqual(lines, [1, 3]);
    assert.strictEqual(document.getText(highlights[0].range), 'StackPanel');
    console.log('fuse-preview lsp answered: ' + highlights.map(h => `${h.range.start.line + 1}:${h.range.start.character + 1}`).join(', '));
}
