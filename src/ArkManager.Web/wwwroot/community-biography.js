(() => {
    const htmlNamespace = "http://www.w3.org/1999/xhtml";
    const elements = new Set(("a abbr article b blockquote br caption code dd del details div dl dt em figcaption figure " +
        "footer h1 h2 h3 h4 h5 h6 header hr i kbd li mark ol p pre s samp section small span strong sub summary sup table " +
        "tbody td th thead tr u ul var").split(" "));
    const attributes = ["class", "id", "style", "title", "lang", "dir", "colspan", "rowspan", "start"];
    const policy = "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'";

    function format(raw) {
        // Template contents stay inert while the allowlisted document is assembled.
        const source = document.createElement("template");
        source.innerHTML = raw;
        const output = document.createElement("div");
        const sheets = [];
        function copy(nodes, parent) {
            for (const node of nodes) {
                if (node.nodeType === Node.TEXT_NODE) {
                    parent.append(node.textContent);
                    continue;
                }
                if (node.namespaceURI !== htmlNamespace) continue;
                if (node.localName === "style") {
                    sheets.push(node.textContent.replace(/<(?=\/style)/gi, "\\3c "));
                    continue;
                }
                if (!elements.has(node.localName)) continue;
                const element = document.createElement(node.localName);
                for (const name of attributes)
                    if (node.hasAttribute(name)) element.setAttribute(name, node.getAttribute(name));
                copy(node.childNodes, element);
                parent.append(element);
            }
        }
        copy(source.content.childNodes, output);
        return output.childElementCount || sheets.length ? { markup: output.innerHTML, css: sheets.join("\n") } : null;
    }

    function render() {
        for (const biography of document.querySelectorAll("[data-workshop-biography]")) {
            const source = biography.querySelector("[data-biography-source]");
            const frame = biography.querySelector("iframe");
            const content = format(source.textContent);
            if (!content) {
                frame.hidden = true;
                frame.removeAttribute("srcdoc");
                source.hidden = false;
                continue;
            }
            const theme = getComputedStyle(biography);
            const defaults = `:root { color: ${theme.color}; font: ${theme.fontSize}/1.5 ${theme.fontFamily}; }
                body { margin: 0; padding: 1rem; overflow-wrap: anywhere; }
                body > :first-child { margin-block-start: 0; } body > :last-child { margin-block-end: 0; }
                pre { white-space: pre-wrap; } table { max-width: 100%; }`;
            frame.srcdoc = `<!doctype html><html dir="auto"><head><meta charset="utf-8">
                <meta http-equiv="Content-Security-Policy" content="${policy}">
                <style>${defaults}\n${content.css}</style></head><body>${content.markup}</body></html>`;
            frame.hidden = false;
            source.hidden = true;
        }
    }

    window.arkWorkshopBiographies = render;
    render();
})();
