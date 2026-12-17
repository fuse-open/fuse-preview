const test = require("node:test")
const assert = require("node:assert/strict")
const { EventEmitter } = require("node:events")

test("the CLI waits for the host to finish handling Ctrl+C", async t => {
    const child = new EventEmitter()
    const killed = []
    child.kill = signal => killed.push(signal)
    t.mock.method(require("node:child_process"), "spawn", () => child)
    const run = require("../../lib/run")
    const before = process.listeners("SIGINT")
    const result = run(["desktop"], { forwardSignals: true })
    const handlers = process.listeners("SIGINT").filter(fn => !before.includes(fn))
    assert.equal(handlers.length, 1)
    handlers[0]()
    // The Windows console delivered Ctrl+C to the host too. Killing it would
    // interrupt cleanup of the app and its temporary files.
    assert.deepEqual(killed, process.platform === "win32" ? [] : ["SIGINT"])
    child.emit("exit", 7, null)
    assert.equal(await result, 7)
    assert.deepEqual(process.listeners("SIGINT"), before)

    const library = run(["desktop"])
    assert.deepEqual(process.listeners("SIGINT"), before)
    child.emit("exit", 0, null)
    assert.equal(await library, 0)
})
