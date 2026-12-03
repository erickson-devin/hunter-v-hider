// PreToolUse hook for Edit/Write: asks before hand-editing Unity scene or prefab YAML.
// These files are Git LFS binaries as far as merging goes, and the project's rule is to
// change them through the running Editor (see CLAUDE.md, scene-wrangler agent).
let raw = '';
process.stdin.on('data', (c) => (raw += c));
process.stdin.on('end', () => {
  let filePath = '';
  try {
    filePath = (JSON.parse(raw).tool_input || {}).file_path || '';
  } catch {
    process.exit(0);
  }
  if (!/\.(unity|prefab)$/i.test(filePath)) process.exit(0);
  process.stdout.write(
    JSON.stringify({
      hookSpecificOutput: {
        hookEventName: 'PreToolUse',
        permissionDecision: 'ask',
        permissionDecisionReason:
          'Hand-editing a Unity scene/prefab. Project rule: change these through the running Editor ' +
          '(unity command script eval, or a SetupTask menu item) so the YAML and LFS pointer stay valid.',
      },
    })
  );
});
