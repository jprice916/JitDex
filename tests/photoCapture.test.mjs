import test from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";

// Test camera lifecycle and failures without a physical camera or extra packages.
const source = await readFile(new URL("../wwwroot/js/photoCapture.js", import.meta.url), "utf8");
const camera = await import(`data:text/javascript;base64,${Buffer.from(source).toString("base64")}`);
const video = () => ({ isConnected: true, srcObject: null, play: async () => {}, videoWidth: 640, videoHeight: 480, readyState: 2 });
function environment(getUserMedia) {
    Object.defineProperty(globalThis, "isSecureContext", { value: true, writable: true, configurable: true });
    Object.defineProperty(globalThis, "navigator", { value: { mediaDevices: { getUserMedia } }, configurable: true });
}
function stream() {
    const track = { stopped: false, stop() { this.stopped = true; } };
    return { active: true, track, getTracks: () => [track] };
}

test("desktop webcam accepts rear-camera preference without requiring it, and stop releases hardware", async () => {
    const media = stream();
    let requested;
    environment(async constraints => { requested = constraints; return media; });
    const view = video();
    assert.equal(await camera.startCamera(view, ""), null);
    assert.deepEqual(requested, { audio: false, video: { facingMode: { ideal: "environment" } } });
    assert.equal(view.srcObject, media);
    camera.stopCamera(view);
    assert.equal(media.track.stopped, true);
    assert.equal(view.srcObject, null);
});

test("permission denial, absent hardware, and insecure contexts return actionable errors", async () => {
    for (const [name, pattern] of [["NotAllowedError", /permission was denied/], ["NotFoundError", /No camera/], ["NotReadableError", /Close other apps/]]) {
        environment(async () => { throw new DOMException("Unavailable", name); });
        assert.match(await camera.startCamera(video(), ""), pattern);
    }
    globalThis.isSecureContext = false;
    assert.match(await camera.startCamera(video(), ""), /HTTPS or localhost/);
});

test("permission granted after navigating away immediately releases the late stream", async () => {
    let grant;
    environment(() => new Promise(resolve => { grant = resolve; }));
    const view = video();
    const pending = camera.startCamera(view, "");
    camera.disposeCamera(view);
    const media = stream();
    grant(media);
    assert.match(await pending, /cancelled/);
    assert.equal(media.track.stopped, true);
    assert.equal(view.srcObject, null);
});

test("switching cameras releases the old device and requests the chosen device", async () => {
    const first = stream(), second = stream();
    const requests = [];
    environment(async constraints => { requests.push(constraints); return requests.length === 1 ? first : second; });
    const view = video();
    await camera.startCamera(view, "");
    await camera.startCamera(view, "usb-webcam");
    assert.equal(first.track.stopped, true);
    assert.deepEqual(requests[1].video, { deviceId: { exact: "usb-webcam" } });
    camera.disposeCamera(view);
    assert.equal(second.track.stopped, true);
});

test("capture creates a downloadable JPEG and navigation revokes its object URL", async () => {
    const media = stream();
    environment(async () => media);
    const revoked = [];
    const originalRevoke = URL.revokeObjectURL;
    URL.revokeObjectURL = url => { revoked.push(url); originalRevoke(url); };
    globalThis.document = { createElement: () => ({ getContext: () => ({ drawImage() {} }), toBlob: callback => callback(new Blob(["jpeg"], { type: "image/jpeg" })) }) };
    try {
        const view = video();
        await camera.startCamera(view, "");
        const result = await camera.capturePhoto(view);
        assert.equal(result.error, null);
        assert.match(result.photo.name, /\.jpg$/);
        assert.match(result.photo.url, /^blob:/);
        assert.equal(result.photo.size, 4);
        camera.disposeCamera(view);
        assert.deepEqual(revoked, [result.photo.url]);
        assert.equal(media.track.stopped, true);
    } finally { URL.revokeObjectURL = originalRevoke; }
});

test("invalid upload preserves existing previews and resets input so the same file can be retried", async () => {
    for (const file of [{ type: "image/heic", size: 20 }, { type: "image/jpeg", size: 0 }, { type: "image/png", size: 16 * 1024 * 1024 }]) {
        const input = { files: [file], value: "selected" };
        const result = await camera.createPreview(input, video());
        assert.equal(result.photo, null);
        assert.match(result.error, /valid JPEG/);
        assert.equal(input.value, "");
    }
    assert.deepEqual(await camera.createPreview({ files: [] }, video()), { photo: null, error: null });
});

test("keeping a photo transfers ownership so camera navigation preserves the collection image", async () => {
    environment(async () => stream());
    const revoked = [];
    const originalRevoke = URL.revokeObjectURL;
    URL.revokeObjectURL = url => { revoked.push(url); originalRevoke(url); };
    globalThis.document = { createElement: () => ({ getContext: () => ({ drawImage() {} }), toBlob: callback => callback(new Blob(["jpeg"], { type: "image/jpeg" })) }) };
    let keptUrl;
    try {
        const view = video();
        await camera.startCamera(view, "");
        const kept = await camera.capturePhoto(view);
        const discarded = await camera.capturePhoto(view);
        keptUrl = kept.photo.url;
        camera.keepPreview(view, keptUrl);
        camera.disposeCamera(view);
        assert.deepEqual(revoked, [discarded.photo.url]);
        assert.equal(await (await fetch(keptUrl)).text(), "jpeg");
    } finally {
        if (keptUrl) originalRevoke(keptUrl);
        URL.revokeObjectURL = originalRevoke;
    }
});
