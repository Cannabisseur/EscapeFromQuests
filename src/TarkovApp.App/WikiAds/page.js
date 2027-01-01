// The one script of the wiki view, run as each document is created while ads are blocked (see
// WikiAds.cs). It adds the style sheet to the wiki's own top-level pages and does nothing else:
// nothing of a page is read but the class of its body, no element is added or removed, and nothing is
// sent anywhere.
((css, host) => {
  if (window !== window.top || location.protocol !== 'https:' || location.hostname !== host) return;
  // A page of the wiki says so in the class of its body. Whatever else the host serves, a check or a
  // challenge page above all, gets nothing added to it.
  const look = () => {
    if (!document.body) return false;
    if (document.body.classList.contains('mediawiki')) {
      const sheet = new CSSStyleSheet();
      sheet.replaceSync(css);
      document.adoptedStyleSheets = [...document.adoptedStyleSheets, sheet];
    }
    return true;
  };
  if (look()) return;
  const watch = new MutationObserver(() => { if (look()) watch.disconnect(); });
  watch.observe(document, { childList: true, subtree: true });
})
