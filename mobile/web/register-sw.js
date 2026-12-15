// PWA: register the shell cache worker (see sw.js). Installable on iOS Safari via "Thêm vào màn hình chính".
if ('serviceWorker' in navigator) {
  window.addEventListener('load', () => navigator.serviceWorker.register('sw.js').catch(() => undefined));
}
