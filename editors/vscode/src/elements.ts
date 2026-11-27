import { execFile } from 'child_process';
import * as path from 'path';
import * as vscode from 'vscode';

// The running app's elements, from 'fuse-preview tree --json', in a tree in the Explorer.
// Selecting one opens its UX and outlines it in the apps (in design mode); Inspect shows its
// properties and the data its bindings see.

export interface ElementNode {
    path: string;
    type: string;
    ux?: string;
    name?: string;
    file?: string;
    line?: number;
    w?: number;
    h?: number;
    visible?: boolean;
    text?: string;
    children?: ElementNode[];
}

export type Run = (args: string[], cwd: string | undefined) => Promise<string>;

export class ElementsProvider implements vscode.TreeDataProvider<ElementNode> {
    private readonly changed = new vscode.EventEmitter<ElementNode | undefined>();
    readonly onDidChangeTreeData = this.changed.event;
    private root: ElementNode | undefined;
    private message = 'Refresh to read the elements of the running app.';

    constructor(private readonly run: Run, private readonly projectDirectory: () => string | undefined) { }

    async refresh(): Promise<void> {
        try {
            this.root = JSON.parse(await this.run(['tree', '--json'], this.projectDirectory()));
            this.message = '';
        } catch (e) {
            this.root = undefined;
            this.message = e instanceof Error ? e.message : String(e);
        }
        this.changed.fire(undefined);
    }

    get emptyMessage(): string {
        return this.message;
    }

    getChildren(node?: ElementNode): ElementNode[] {
        if (!node)
            return this.root ? [this.root] : [];
        return node.children ?? [];
    }

    getTreeItem(node: ElementNode): vscode.TreeItem {
        let label = node.ux ? `${node.ux} (${node.type})` : node.type;
        if (node.name)
            label += ` #${node.name}`;
        if (node.text)
            label += ` "${node.text}"`;

        const item = new vscode.TreeItem(label,
            node.children && node.children.length > 0
                ? (node.path.split('/').length < 3 ? vscode.TreeItemCollapsibleState.Expanded : vscode.TreeItemCollapsibleState.Collapsed)
                : vscode.TreeItemCollapsibleState.None);

        const size = node.w !== undefined ? `${node.w}×${node.h}` : '';
        const where = node.file ? `${node.file}:${node.line}` : '';
        item.description = [size, where, node.visible === false ? 'hidden' : ''].filter(s => s).join('  ');
        item.tooltip = `${label}\n${where}\nplace ${node.path || 'root'}`;
        item.contextValue = 'element';
        if (node.visible === false)
            item.iconPath = new vscode.ThemeIcon('eye-closed');
        item.command = { command: 'fusePreview.showElement', title: 'Show', arguments: [node] };
        return item;
    }
}

// Opens the element's UX line, and has the apps outline it (they do in design mode).
export async function showElement(node: ElementNode, run: Run, projectDirectory: string | undefined): Promise<void> {
    if (!node.file || !node.line || !projectDirectory)
        return;
    const file = path.join(projectDirectory, node.file);
    const line = node.line - 1;
    await vscode.window.showTextDocument(vscode.Uri.file(file), {
        selection: new vscode.Range(line, 0, line, 0),
        preserveFocus: true,
    });
    run(['highlight', `${file}:${node.line}`], projectDirectory).catch(() => { /* No preview, or not in design mode. */ });
}

// Runs fuse-preview with the arguments; rejects with what it printed when it fails.
export function runner(command: () => string[], isWindows: boolean): Run {
    return (args, cwd) => new Promise((resolve, reject) => {
        const [program, ...programArgs] = command();
        execFile(program, [...programArgs, ...args], { cwd, shell: isWindows, maxBuffer: 64 * 1024 * 1024 },
            (error, stdout, stderr) => {
                if (error)
                    reject(new Error((stderr || stdout || error.message).trim()));
                else
                    resolve(stdout);
            });
    });
}
