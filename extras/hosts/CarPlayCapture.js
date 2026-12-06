(() => {
  let painted = 0;
  let sent = -1;
  let wasLive = false;
  const drawImage = CanvasRenderingContext2D.prototype.drawImage;
  CanvasRenderingContext2D.prototype.drawImage = function (...args) {
    const result = drawImage.apply(this, args);
    if (this.canvas.id === 'screen') painted++;
    return result;
  };
  const copy = document.createElement('canvas');
  copy.width = copy.height = 512;
  const context = copy.getContext('2d', { willReadFrequently: true, alpha: false });
  window.gtaCarPlayKey = key => {
    const screen = document.getElementById('screen');
    if (screen && !screen.inert) {
      return !screen.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
    }
    return false;
  };
  window.gtaCarPlayFrame = () => {
    const screen = document.getElementById('screen');
    if (!screen || !painted || !document.querySelector('[data-session="live"]')) {
      wasLive = false;
      return 'waiting';
    }
    if (!wasLive) {
      wasLive = true;
      const focus = document.getElementById('btn-focus');
      if (focus?.getAttribute('aria-pressed') === 'false') focus.click();
      window.gtaCarPlayKey('Shift');
    }
    if (sent === painted) return '';
    sent = painted;
    context.drawImage(screen, 0, 0, 512, 512);
    const bytes = context.getImageData(0, 0, 512, 512).data;
    for (let index = 0; index < bytes.length; index += 4) {
      const red = bytes[index];
      bytes[index] = bytes[index + 2];
      bytes[index + 2] = red;
    }
    let pixels = '';
    for (let index = 0; index < bytes.length; index += 16384) {
      pixels += String.fromCharCode.apply(null, bytes.subarray(index, index + 16384));
    }
    return { width: screen.width, height: screen.height, pixels: btoa(pixels) };
  };
})();
