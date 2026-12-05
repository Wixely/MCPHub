window.mcphubConsole = {
    // Copying needs a secure context (HTTPS or localhost); elsewhere the key stays selectable by hand.
    copy: async function (text) {
        try {
            await navigator.clipboard.writeText(text);
            return true;
        } catch {
            return false;
        }
    },

    // Hands the browser a file the hub produced (a settings archive, a log), as a download.
    download: function (fileName, base64, contentType) {
        const bytes = Uint8Array.from(atob(base64), c => c.charCodeAt(0));
        const url = URL.createObjectURL(new Blob([bytes], { type: contentType || "application/octet-stream" }));
        const link = document.createElement("a");
        link.href = url;
        link.download = fileName;
        document.body.appendChild(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    },

    // Keeps a scrolling element pinned to its bottom while the reader is already there (a live log).
    isAtBottom: function (element) {
        return !element || element.scrollHeight - element.scrollTop - element.clientHeight < 24;
    },
    scrollToBottom: function (element) {
        if (element) element.scrollTop = element.scrollHeight;
    }
};
