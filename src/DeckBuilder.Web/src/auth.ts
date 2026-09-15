/** Opens the sign-in flow in a popup so the app keeps its state; resolves 'ok', 'closed' or 'blocked'. */
export function openLoginPopup(url: string): Promise<'ok' | 'closed' | 'blocked'> {
  return new Promise((resolve) => {
    const w = 520;
    const h = 680;
    const left = Math.max(0, window.screenX + (window.outerWidth - w) / 2);
    const top = Math.max(0, window.screenY + (window.outerHeight - h) / 2);
    let popup: Window | null = null;
    try {
      popup = window.open(url, 'deckbuilder-login', `popup=yes,width=${w},height=${h},left=${left},top=${top}`);
    } catch {
      popup = null;
    }
    if (!popup) {
      resolve('blocked');
      return;
    }
    const opened = popup;
    let done = false;
    const finish = (result: 'ok' | 'closed') => {
      if (done) return;
      done = true;
      window.removeEventListener('message', onMessage);
      clearInterval(timer);
      resolve(result);
    };
    const onMessage = (e: MessageEvent) => {
      const data = e.data as { type?: string } | null;
      if (data && data.type === 'deckbuilder-auth') {
        try {
          opened.close();
        } catch {
          // ignore
        }
        finish('ok');
      }
    };
    window.addEventListener('message', onMessage);
    const timer = setInterval(() => {
      if (opened.closed) finish('closed');
    }, 400);
  });
}
