const fs = require("node:fs");
const path = require("node:path");

// BusyBox's install trigger creates links that APK does not remove with the package.
for (const directory of ["/bin", "/sbin", "/usr/bin", "/usr/sbin"]) {
  for (const entry of fs.readdirSync(directory, { withFileTypes: true })) {
    if (!entry.isSymbolicLink()) continue;
    const command = path.join(directory, entry.name);
    if (path.resolve(directory, fs.readlinkSync(command)) === "/bin/busybox") {
      fs.unlinkSync(command);
    }
  }
}

// Removing alpine-baselayout also removes the original user/group files.
fs.writeFileSync(
  "/etc/passwd",
  "root:x:0:0:root:/root:/sbin/nologin\nnonroot:x:65532:65532:nonroot:/home/nonroot:/sbin/nologin\n",
);
fs.writeFileSync("/etc/group", "root:x:0:\nnonroot:x:65532:\n");
