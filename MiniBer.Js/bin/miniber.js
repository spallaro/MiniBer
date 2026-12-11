#!/usr/bin/env node
/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { run } from "./tool.js";

process.exitCode = run(process.argv.slice(2), text => process.stdout.write(text), text => process.stderr.write(text));
