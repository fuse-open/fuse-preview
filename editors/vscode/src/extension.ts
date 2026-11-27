import { execFile } from 'child_process';
import * as path from 'path';
import * as vscode from 'vscode';
import { LanguageClient, LanguageClientOptions, ServerOptions } from 'vscode-languageclient/node';
import { ElementNode, ElementsProvider, runner, showElement } from './elements';

// Runs 'fuse-preview lsp' for the UX files, so that in design mode the running preview outlines
// the element under the cursor, and adds commands to start a preview and turn design mode on
// and off. It works next to the Fuse Open extension, which serves Fuse Studio.

let client: LanguageClient | undefined;

const isWindows = process.platform === 'win32';

// fusePreview.command: the program and any arguments before fuse-preview's own.
function command(): string[] {
    const configured = vscode.workspace.getConfiguration('fusePreview').get<string[]>('command');
    return configured && configured.length > 0 ? configured : ['fuse-preview'];
}

// Where fuse-preview looks for the project: the active UX file's folder (it searches upwards),
// else the first workspace folder.
function projectDirectory(): string | undefined {
    const document = vscode.window.activeTextEditor?.document;
    if (document && document.uri.scheme === 'file')
        return path.dirname(document.uri.fsPath);
    return vscode.workspace.workspaceFolders?.[0]?.uri.fsPath;
}

export async function activate(context: vscode.ExtensionContext): Promise<void> {
    const [program, ...programArgs] = command();

    // npm installs fuse-preview as a .cmd on Windows, which only a shell runs.
    const serverOptions: ServerOptions = {
        command: program,
        args: [...programArgs, 'lsp'],
        options: { shell: isWindows },
    };
    const clientOptions: LanguageClientOptions = {
        // By pattern, so UX files are served whichever extension gives them their language.
        documentSelector: [{ scheme: 'file', pattern: '**/*.ux' }],
    };

    client = new LanguageClient('fusePreview', 'Fuse Preview', serverOptions, clientOptions);

    // The app's elements, and what to do with them.
    const run = runner(command, isWindows);
    const output = vscode.window.createOutputChannel('Fuse Preview App');
    const elements = new ElementsProvider(run, projectDirectory);
    const view = vscode.window.createTreeView('fusePreview.elements', { treeDataProvider: elements });
    context.subscriptions.push(
        output,
        view,
        vscode.commands.registerCommand('fusePreview.refreshElements', async () => {
            await elements.refresh();
            view.message = elements.emptyMessage || undefined;
        }),
        vscode.commands.registerCommand('fusePreview.showElement', (node: ElementNode) => showElement(node, run, projectDirectory())),
        vscode.commands.registerCommand('fusePreview.inspectElement', async (node: ElementNode) => {
            output.show(true);
            try {
                output.appendLine(await run(['inspect', node.path || '/'], projectDirectory()));
            } catch (e) {
                output.appendLine(e instanceof Error ? e.message : String(e));
            }
        }),
        vscode.commands.registerCommand('fusePreview.runJavaScript', async () => {
            const code = await vscode.window.showInputBox({ prompt: 'JavaScript to run in the app (require() works)', placeHolder: "require('FuseJS/Environment').android" });
            if (!code)
                return;
            output.show(true);
            output.appendLine('> ' + code);
            try {
                output.appendLine((await run(['js', code], projectDirectory())).trimEnd());
            } catch (e) {
                output.appendLine(e instanceof Error ? e.message : String(e));
            }
        }),
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('fusePreview.start', startPreview),
        vscode.commands.registerCommand('fusePreview.designOn', () => setDesignMode(true)),
        vscode.commands.registerCommand('fusePreview.designOff', () => setDesignMode(false)),
    );

    try {
        await client.start();
    } catch (e) {
        vscode.window.showWarningMessage(
            `Fuse Preview could not run '${[program, ...programArgs].join(' ')} lsp': ${e instanceof Error ? e.message : e}. `
            + "Install it with 'npm install -g @fuse-open/fuse-preview', or set fusePreview.command.");
    }
}

export function deactivate(): Thenable<void> | undefined {
    return client?.stop();
}

// Starts a preview in a terminal, where its keys (d for design mode, r, b) work.
async function startPreview(): Promise<void> {
    const targets = [
        { label: 'android', description: 'a device, or the only emulator attached' },
        { label: 'android-emu', description: 'an emulator, starting one if none is running' },
    ];
    if (process.platform === 'darwin') {
        targets.push(
            { label: 'ios-sim', description: 'the iOS simulator' },
            { label: 'ios', description: 'an iOS device' });
    }

    const picked = await vscode.window.showQuickPick(targets, { canPickMany: true, placeHolder: 'Preview on' });
    if (!picked || picked.length === 0)
        return;

    const [program, ...programArgs] = command();
    const args = [...programArgs, ...picked.map(target => target.label)];
    const terminal = vscode.window.createTerminal({
        name: 'fuse-preview',
        cwd: projectDirectory(),
        shellPath: isWindows ? 'cmd.exe' : program,
        shellArgs: isWindows ? ['/c', program, ...args] : args,
    });
    terminal.show();
}

function setDesignMode(on: boolean): void {
    const [program, ...programArgs] = command();
    execFile(program, [...programArgs, 'design', on ? 'on' : 'off'], { cwd: projectDirectory(), shell: isWindows },
        (error, stdout, stderr) => {
            const message = (stdout || stderr || (error ? error.message : '')).trim();
            if (error)
                vscode.window.showErrorMessage(message);
            else
                vscode.window.setStatusBarMessage(message, 4000);
        });
}
