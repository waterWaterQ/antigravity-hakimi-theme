import { spawn, spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
const script = fileURLToPath(new URL('./server.py', import.meta.url));
const runtimes = process.platform === 'win32' ? [['py', '-3'], ['python']] : [['python3']];
const env = { ...process.env, PYTHON_MANAGER_AUTOMATIC_INSTALL: 'false' };
delete env.PYLAUNCHER_ALLOW_INSTALL;
delete env.PYLAUNCHER_ALWAYS_INSTALL;
const runtime = runtimes.find(([command, ...flags]) =>
  spawnSync(command, [...flags, '-c', 'import sys; sys.exit(sys.version_info < (3, 10))'], {
    env, stdio: 'ignore', windowsHide: true,
  }).status === 0
);

if (!runtime) {
  console.error('Python 3.10+ is required to start hakimi-meme.');
  process.exitCode = 1;
} else {
  const [command, ...flags] = runtime;
  const child = spawn(command, [...flags, '-B', '-X', 'utf8', script], { env, stdio: 'inherit', windowsHide: true });
  child.once('error', error => {
    console.error(error.message);
    process.exitCode = 1;
  });
  child.once('exit', code => { process.exitCode = code ?? 1; });
  process.once('SIGTERM', () => child.kill());
}
