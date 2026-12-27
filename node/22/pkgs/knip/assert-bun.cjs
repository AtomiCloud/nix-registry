// Node honors this preload and fails; the alternate runtime passes.
// A version-only smoke check would also succeed with the wrong interpreter.
if (!process.versions.bun) throw new Error('The launcher selected the wrong runtime');
