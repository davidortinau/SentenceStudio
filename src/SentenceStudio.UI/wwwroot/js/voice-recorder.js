// The learner's own voice, recorded and played back in the page (BrowserVoiceRecorder.cs). The
// recording is a blob in this page's memory: it is never sent to the server.
let session = 0;
let recorder = null;
let chunks = [];
let url = null;
let audio = null;

function release(stream) {
    stream.getTracks().forEach(track => track.stop());
}

function forgetRecording() {
    stopPlayback();
    if (url) URL.revokeObjectURL(url);
    url = null;
}

export async function start() {
    const mine = ++session;
    stopPlayback();
    // Both are missing on a page that is not served securely.
    if (!navigator.mediaDevices?.getUserMedia || !window.MediaRecorder) return "failed";
    let stream;
    try {
        stream = await navigator.mediaDevices.getUserMedia({ audio: true });
    } catch (e) {
        console.warn("[voice-recorder] microphone:", e.name);
        return e.name === "NotAllowedError" || e.name === "SecurityError" ? "denied" : "failed";
    }
    // The learner went on while the browser was still asking.
    if (mine !== session) {
        release(stream);
        return "failed";
    }
    try {
        const taken = [];
        const next = new MediaRecorder(stream);
        next.ondataavailable = e => { if (e.data.size > 0) taken.push(e.data); };
        next.start();
        recorder = next;
        chunks = taken;
        return "started";
    } catch (e) {
        console.warn("[voice-recorder] recording:", e.name);
        release(stream);
        return "failed";
    }
}

export async function stop() {
    const ending = recorder;
    const taken = chunks;
    const mine = session;
    recorder = null;
    chunks = [];
    if (!ending) return false;
    if (ending.state !== "inactive") {
        await new Promise(resolve => {
            ending.onstop = resolve;
            ending.stop();
        });
    }
    release(ending.stream);
    if (mine !== session || taken.length === 0) return false;
    forgetRecording();
    url = URL.createObjectURL(new Blob(taken, { type: ending.mimeType }));
    return true;
}

export async function play(ended) {
    stopPlayback();
    if (!url) return false;
    const playing = new Audio(url);
    audio = playing;
    playing.onended = () => {
        if (audio !== playing) return;
        audio = null;
        ended.invokeMethodAsync("OnEnded").catch(e => console.warn("[voice-recorder] end:", e));
    };
    try {
        await playing.play();
        return true;
    } catch (e) {
        // Stopping it while it starts is not a failure to report.
        if (audio !== playing) return true;
        audio = null;
        console.warn("[voice-recorder] playback:", e.name);
        return false;
    }
}

export function stopPlayback() {
    if (!audio) return;
    const playing = audio;
    audio = null;
    playing.onended = null;
    playing.pause();
}

export function discard() {
    session++;
    if (recorder) {
        const ending = recorder;
        recorder = null;
        chunks = [];
        if (ending.state !== "inactive") ending.stop();
        release(ending.stream);
    }
    forgetRecording();
}
