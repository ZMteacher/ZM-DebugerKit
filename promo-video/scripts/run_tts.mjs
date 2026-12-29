import { spawnSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const rootDir = path.resolve(__dirname, "..");
const venvPythonWin = path.join(rootDir, ".venv-voice", "Scripts", "python.exe");
const venvPythonUnix = path.join(rootDir, ".venv-voice", "bin", "python");

const pythonExe = fs.existsSync(venvPythonWin)
  ? venvPythonWin
  : fs.existsSync(venvPythonUnix)
  ? venvPythonUnix
  : "python";

const scriptPath = path.join(rootDir, "scripts", "generate_voiceover.py");
const args = [scriptPath, ...process.argv.slice(2)];

console.log(`[run-tts] Using Python: ${pythonExe}`);
const result = spawnSync(pythonExe, args, {
  cwd: rootDir,
  stdio: "inherit",
});

process.exit(result.status ?? 1);
