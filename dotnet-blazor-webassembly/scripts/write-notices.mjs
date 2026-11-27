import { readFile, writeFile } from "node:fs/promises";

let notices = "Customer Authentication WebAssembly browser dependencies\n\nThe browser bundle combines the following unmodified upstream library implementations with the SDK adapter and scoped HTTP transport. Library license terms follow.\n";
for (const [name, license] of [["oidc-client-ts", "LICENSE"], ["jose", "LICENSE.md"], ["jwt-decode", "LICENSE"]]) {
    const root = new URL(`../node_modules/${name}/`, import.meta.url);
    const metadata = JSON.parse(await readFile(new URL("package.json", root), "utf8"));
    notices += `\n${name} ${metadata.version}\n${"=".repeat(70)}\n${await readFile(new URL(license, root), "utf8")}\n`;
}
await writeFile(new URL("../src/Customer.Authentication.BlazorWebAssembly/wwwroot/THIRD-PARTY-NOTICES.txt", import.meta.url), notices.replace(/\r?\n/g, "\r\n"));
