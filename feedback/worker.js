// Receives a report from SimpleTube and keeps it in a private GitHub repository:
// the whole text as a file (reports/<month>/<id>.txt) and a short issue that links it, so the owner is notified.
// POST /report  {"app":"SimpleTube","version":"0.15","language":"cs","mode":"Kids","message":"...","report":"..."}
// The program needs no account and holds no key; the token (fine-grained, this repository only: contents and issues) is the secret GITHUB_TOKEN.
const MAX = 3 * 1024 * 1024;

function answer(data, status = 200) {
  return new Response(JSON.stringify(data), { status, headers: { "content-type": "application/json" } });
}

function base64(text) {
  const bytes = new TextEncoder().encode(text);
  let s = "";
  for (let i = 0; i < bytes.length; i += 0x8000) s += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
  return btoa(s);
}

async function github(env, method, path, body) {
  const r = await fetch("https://api.github.com/repos/" + env.REPO + path, {
    method,
    headers: {
      authorization: "Bearer " + env.GITHUB_TOKEN, accept: "application/vnd.github+json",
      "x-github-api-version": "2022-11-28", "user-agent": "simpletube-feedback", "content-type": "application/json",
    },
    body: JSON.stringify(body),
  });
  if (!r.ok) throw new Error("GitHub " + r.status + ": " + (await r.text()).slice(0, 300));
  return r.json();
}

// short single-line values from the program
function field(v, n) { return String(v == null ? "" : v).replace(/[\r\n`]/g, " ").trim().slice(0, n); }

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.pathname !== "/report") return new Response("SimpleTube", { status: 404 });
    if (request.method !== "POST") return answer({ error: "POST only" }, 405);
    const ip = request.headers.get("cf-connecting-ip") || "?";
    if (!(await env.PER_COMPUTER.limit({ key: ip })).success || !(await env.ALL.limit({ key: "all" })).success)
      return answer({ error: "too many reports, try again in a minute" }, 429);
    if (Number(request.headers.get("content-length") || 0) > MAX) return answer({ error: "too large" }, 413);
    const text = await request.text();
    if (text.length > MAX) return answer({ error: "too large" }, 413);
    let r;
    try { r = JSON.parse(text); } catch { return answer({ error: "not JSON" }, 400); }
    if (!r || r.app !== "SimpleTube" || typeof r.report !== "string") return answer({ error: "not a SimpleTube report" }, 400);

    const version = field(r.version, 20), language = field(r.language, 10), mode = field(r.mode, 20);
    // the user's own words stay inside a fence: no mentions, links or formatting in the issue
    const message = String(r.message || "").replace(/~~~/g, "~ ~ ~").trim().slice(0, 5000);
    const now = new Date().toISOString();
    const id = now.slice(0, 19).replace(/[-:T]/g, "") + "-" + crypto.randomUUID().slice(0, 6);
    const path = "reports/" + now.slice(0, 7) + "/" + id + ".txt";
    try {
      await github(env, "PUT", "/contents/" + path, {
        message: "Report " + id,
        content: base64("SimpleTube " + version + ", " + language + ", " + mode + ", " + now + "\n\nMessage:\n" + message + "\n\n" + r.report),
      });
      const firstLine = field(message.split("\n")[0], 70);
      const issue = await github(env, "POST", "/issues", {
        title: version + " " + language + " " + mode + ": " + (firstLine || "(no message)"),
        body: "~~~text\n" + (message || "(no message)") + "\n~~~\n\nVersion " + version + ", language " + language + ", mode " + mode +
          "\n\nThe whole report: [" + path + "](https://github.com/" + env.REPO + "/blob/main/" + path + ")",
        labels: ["report"],
      });
      return answer({ ok: true, number: issue.number });
    } catch (e) {
      console.log(String(e));
      return answer({ error: "could not be saved" }, 502);
    }
  },
};
