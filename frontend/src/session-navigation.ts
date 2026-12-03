export function replaceSessionPage(path: string) {
  // Reload the document after a session change rather than reusing client state.
  window.location.replace(path);
}
