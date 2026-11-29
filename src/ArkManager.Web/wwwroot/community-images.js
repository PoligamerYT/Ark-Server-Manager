(() => {
    const limits = {
        avatar: { width: 128, height: 128, bytes: 40_000, count: 1 },
        screenshots: { width: 1440, height: 900, bytes: 280_000, count: 3 }
    };
    const encode = (canvas, quality) => new Promise(resolve => canvas.toBlob(resolve, "image/webp", quality));
    const previews = new WeakMap();
    const clamp = (value, min, max) => Math.max(min, Math.min(max, value));
    const imageMessages = () => document.getElementById("community-image-text").dataset;

    async function readImage(file, messages) {
        if (file.size > 16_000_000 || !/^image\/(png|jpeg|webp|avif)$/.test(file.type))
            throw new Error(messages.format);
        const image = await createImageBitmap(file).catch(() => { throw new Error(messages.failed); });
        if (image.width * image.height > 40_000_000) {
            image.close();
            throw new Error(messages.resolution);
        }
        return image;
    }

    const largestRadius = image => Math.min(image.width, image.height) / 2;
    const centeredCrop = image => ({ x: image.width / 2, y: image.height / 2, radius: largestRadius(image) });

    function drawCrop(canvas, image, { x, y, radius }) {
        const context = canvas.getContext("2d");
        context.clearRect(0, 0, canvas.width, canvas.height);
        context.drawImage(image, x - radius, y - radius, radius * 2, radius * 2, 0, 0, canvas.width, canvas.height);
    }

    async function optimize(file, kind, messages, avatar) {
        const preview = avatar?.image;
        const image = preview ?? await readImage(file, messages);
        try {
            const setting = limits[kind];
            const scale = Math.min(1, setting.width / image.width, setting.height / image.height);
            const canvas = document.createElement("canvas");
            if (kind === "avatar") {
                const crop = avatar?.crop ?? centeredCrop(image);
                canvas.width = canvas.height = clamp(Math.round(crop.radius * 2), 1, setting.width);
                drawCrop(canvas, image, crop);
            } else {
                canvas.width = Math.max(1, Math.round(image.width * scale));
                canvas.height = Math.max(1, Math.round(image.height * scale));
                canvas.getContext("2d").drawImage(image, 0, 0, canvas.width, canvas.height);
            }
            for (const quality of [.9, .84, .76, .68]) {
                const blob = await encode(canvas, quality);
                if (blob?.type === "image/webp" && blob.size <= setting.bytes)
                    return new File([blob], kind + ".webp", { type: "image/webp" });
            }
            throw new Error(messages.budget);
        } finally {
            if (!preview) image.close();
        }
    }

    function avatarEditor(form) {
        const dialog = form.querySelector("[data-avatar-editor]");
        const existing = previews.get(dialog);
        if (existing) return existing;

        const input = form.elements.namedItem("avatar");
        const resetAvatar = form.elements.namedItem("removeAvatar");
        const status = form.querySelector("[data-community-media-status]");
        const profile = form.querySelector("[data-avatar-profile]");
        const avatar = profile.querySelector(".community-avatar");
        const toggle = profile.querySelector("[data-avatar-toggle]");
        const menu = profile.querySelector("[data-avatar-menu]");
        const result = profile.querySelector("[data-avatar-result]");
        const change = menu.querySelector("[data-avatar-change]");
        const edit = menu.querySelector("[data-avatar-edit]");
        const remove = menu.querySelector("[data-avatar-remove]");
        const undo = menu.querySelector("[data-avatar-undo]");
        const hasSavedAvatar = avatar.querySelector("img") !== null;
        const photo = dialog.querySelector("[data-avatar-photo]");
        const selection = photo.querySelector("[data-avatar-selection]");
        const canvas = photo.querySelector("[data-avatar-image]");
        const editor = {};
        editor.setMenu = (open, focusToggle = false) => {
            menu.hidden = !open;
            toggle.setAttribute("aria-expanded", String(open));
            if (focusToggle) toggle.focus();
        };
        profile.addEventListener("focusout", event => {
            if (!menu.hidden && !profile.contains(event.relatedTarget)) editor.setMenu(false);
        });
        const renderProfile = () => {
            const removed = resetAvatar.value === "1";
            avatar.toggleAttribute("data-avatar-removed", removed);
            result.hidden = edit.hidden = !editor.confirmed;
            remove.hidden = !editor.confirmed && (!hasSavedAvatar || removed);
            undo.hidden = !removed;
        };
        const render = () => {
            const { image, crop } = editor.draft;
            selection.style.setProperty("--crop-x", crop.x / image.width * 100 + "%");
            selection.style.setProperty("--crop-y", crop.y / image.height * 100 + "%");
            selection.style.setProperty("--crop-size", crop.radius * 2 / image.width * 100 + "%");
        };
        const open = draft => {
            editor.draft = draft;
            const { image } = draft;
            const scale = Math.min(1, 1280 / Math.max(image.width, image.height));
            canvas.width = Math.max(1, Math.round(image.width * scale));
            canvas.height = Math.max(1, Math.round(image.height * scale));
            canvas.getContext("2d").drawImage(image, 0, 0, canvas.width, canvas.height);
            photo.style.setProperty("--avatar-aspect", image.width / image.height);
            render();
            dialog.showModal();
        };
        const restoreInput = () => {
            if (!editor.confirmed) {
                input.value = "";
                return;
            }
            const files = new DataTransfer();
            files.items.add(editor.confirmed.file);
            input.files = files.files;
        };
        const move = ({ x, y, radius }, dx, dy) => {
            const { image } = editor.draft;
            editor.draft.crop = { x: clamp(x + dx, radius, image.width - radius), y: clamp(y + dy, radius, image.height - radius), radius };
            render();
        };
        const resize = ({ x, y, radius }, delta) => {
            const { image } = editor.draft;
            const max = Math.min(x, y, image.width - x, image.height - y);
            const min = Math.min(max, Math.max(0.5, largestRadius(image) / 8));
            editor.draft.crop = { x, y, radius: clamp(radius + delta, min, max) };
            render();
        };

        dialog.querySelector("[data-avatar-reset]").addEventListener("click", () => {
            editor.draft.crop = centeredCrop(editor.draft.image);
            render();
            selection.focus();
        });
        dialog.querySelector("[data-avatar-cancel]").addEventListener("click", () => dialog.close());
        dialog.querySelector("[data-avatar-apply]").addEventListener("click", () => {
            const { draft, confirmed } = editor;
            if (confirmed && confirmed.image !== draft.image) confirmed.image.close();
            editor.confirmed = draft;
            drawCrop(result, draft.image, draft.crop);
            resetAvatar.value = "0";
            renderProfile();
            dialog.close();
        });
        dialog.addEventListener("close", () => {
            const draft = editor.draft;
            if (draft && draft.image !== editor.confirmed?.image) draft.image.close();
            editor.draft = null;
            restoreInput();
        });
        change.addEventListener("click", () => {
            editor.setMenu(false, true);
            input.click();
        });
        edit.addEventListener("click", () => {
            editor.setMenu(false, true);
            if (!editor.loading && editor.confirmed) open({ ...editor.confirmed });
        });
        remove.addEventListener("click", () => {
            editor.setMenu(false, true);
            editor.loading = null;
            editor.confirmed?.image.close();
            editor.confirmed = null;
            resetAvatar.value = hasSavedAvatar ? "1" : "0";
            input.value = "";
            status.textContent = "";
            renderProfile();
        });
        undo.addEventListener("click", () => {
            editor.setMenu(false, true);
            resetAvatar.value = "0";
            renderProfile();
        });

        let drag;
        selection.addEventListener("pointerdown", event => {
            if (event.button !== 0 || drag) return;
            selection.setPointerCapture(event.pointerId);
            drag = { id: event.pointerId, x: event.clientX, y: event.clientY, crop: editor.draft.crop,
                scale: editor.draft.image.width / photo.getBoundingClientRect().width,
                resize: event.target.hasAttribute("data-avatar-resize") };
        });
        selection.addEventListener("pointermove", event => {
            if (drag?.id !== event.pointerId || !editor.draft) return;
            const dx = (event.clientX - drag.x) * drag.scale;
            const dy = (event.clientY - drag.y) * drag.scale;
            if (drag.resize) resize(drag.crop, (dx + dy) / Math.SQRT2);
            else move(drag.crop, dx, dy);
        });
        selection.addEventListener("lostpointercapture", () => { drag = undefined; });
        selection.addEventListener("keydown", event => {
            const { crop } = editor.draft;
            const step = Math.max(1, crop.radius * (event.shiftKey ? .25 : .06));
            switch (event.key) {
                case "ArrowLeft": move(crop, -step, 0); break;
                case "ArrowRight": move(crop, step, 0); break;
                case "ArrowUp": move(crop, 0, -step); break;
                case "ArrowDown": move(crop, 0, step); break;
                case "+": case "=": resize(crop, step); break;
                case "-": resize(crop, -step); break;
                default: return;
            }
            event.preventDefault();
        });

        editor.select = async file => {
            const messages = imageMessages();
            editor.loading = file;
            status.textContent = file ? messages.preparing : "";
            if (!file) { restoreInput(); return; }
            try {
                const image = await readImage(file, messages);
                if (editor.loading !== file || !dialog.isConnected) { image.close(); return; }
                open({ file, image, crop: centeredCrop(image) });
                status.textContent = "";
            } catch (error) {
                if (editor.loading !== file) return;
                restoreInput();
                status.textContent = error instanceof Error ? error.message : messages.failed;
            } finally {
                if (editor.loading === file) editor.loading = null;
            }
        };
        previews.set(dialog, editor);
        return editor;
    }

    document.addEventListener("change", event => {
        const input = event.target;
        if (!(input instanceof HTMLInputElement) || !input.matches("[data-community-media][name=avatar]")) return;
        avatarEditor(input.form).select(input.files[0]);
    });

    document.addEventListener("click", event => {
        if (!(event.target instanceof Element)) return;
        const toggle = event.target.closest("[data-avatar-toggle]");
        if (toggle) {
            avatarEditor(toggle.form).setMenu(toggle.getAttribute("aria-expanded") !== "true");
            return;
        }
        const menu = document.querySelector("[data-avatar-menu]:not([hidden])");
        if (menu && !menu.contains(event.target)) avatarEditor(menu.closest("form")).setMenu(false);
    });

    document.addEventListener("keydown", event => {
        if (event.key !== "Escape") return;
        const menu = document.querySelector("[data-avatar-menu]:not([hidden])");
        if (!menu) return;
        event.preventDefault();
        avatarEditor(menu.closest("form")).setMenu(false, true);
    });

    document.addEventListener("error", event => {
        if (event.target instanceof HTMLImageElement && event.target.matches("[data-workshop-avatar]"))
            event.target.hidden = true;
    }, true);

    document.addEventListener("submit", async event => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement) || !form.matches("[data-community-media-form]") || form.dataset.mediaReady === "true")
            return;
        const input = form.querySelector("input[data-community-media]");
        if (!input?.files.length) return;
        event.preventDefault();
        if (form.dataset.mediaBusy === "true") return;
        const status = form.querySelector("[data-community-media-status]");
        const messages = imageMessages();
        const editor = previews.get(form.querySelector("[data-avatar-editor]"));
        if (editor && (editor.loading || editor.draft || !editor.confirmed)) return;
        form.dataset.mediaBusy = "true";
        status.textContent = messages.preparing;
        try {
            const originals = Array.from(input.files);
            if (originals.length > limits[input.name].count)
                throw new Error(messages.count.replace("{0}", limits[input.name].count));
            const files = new DataTransfer();
            for (const file of originals) files.items.add(await optimize(file, input.name, messages, editor?.confirmed));
            if (originals.length !== input.files.length || originals.some((file, index) => input.files[index] !== file)) return;
            input.files = files.files;
            form.dataset.mediaReady = "true";
            status.textContent = messages.uploading;
            form.requestSubmit(event.submitter);
        } catch (error) {
            status.textContent = error instanceof Error ? error.message : messages.failed;
        } finally {
            delete form.dataset.mediaBusy;
            delete form.dataset.mediaReady;
        }
    });
})();
