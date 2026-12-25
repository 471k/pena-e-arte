// Load test of the assistant's server side (SUPPORT-ASSISTANT, run 18): 50 people chat for two minutes.
//
// LOCAL ONLY, against a stand-in for the AI provider, so it costs nothing. Never point BASE_URL at a hosted site.
// First start the API with the stand-in (tests/Pena_e_Arte.SupportEval, mode "serve"), then from the repo's root:
//   k6 run -e TOKENS=<results folder>/load-tokens.json load-tests/support-assistant.js
//
// Everything except the model's answer is real: sign-in check, limits, MySQL search, counting in MySQL and Redis, the check
// of the answer, storing the chat. So `own_time` is what our side adds to the 1.2 to 3 seconds of the stand-in.

import http from "k6/http";
import { check, sleep } from "k6";
import { SharedArray } from "k6/data";
import { Rate, Trend } from "k6/metrics";

const BASE_URL = __ENV.BASE_URL || "http://127.0.0.1:5079";
const tokens = new SharedArray("tokens", () => JSON.parse(open(__ENV.TOKENS)));
const questions = [
  "how do i add an artist", "where do i change my opening hours", "how do i refund a client", "can i export my clients",
  "where do i see what i earned", "how do i make a gift card", "how do i move an appointment", "where are the consent forms",
];

const errors = new Rate("message_errors");
const answered = new Rate("answered");
const messageTime = new Trend("message_time", true);

export const options = {
  scenarios: { chat: { executor: "constant-vus", vus: 50, duration: "2m" } },
  thresholds: { message_errors: ["rate<0.01"], message_time: ["p(95)<5000"] },
};

let chat = null;
let sent = 0;

export default function () {
  const headers = { Authorization: `Bearer ${tokens[(__VU - 1) % tokens.length]}`, "Content-Type": "application/json" };
  if (chat === null || sent >= 15) {
    const started = http.post(`${BASE_URL}/api/v1/support/conversations`, "{}", { headers, tags: { name: "start" } });
    if (!check(started, { "chat started": (r) => r.status === 201 })) { errors.add(true); sleep(5); return; }
    chat = started.json("id") || started.json("conversationId");
    sent = 0;
  }

  const reply = http.post(
    `${BASE_URL}/api/v1/support/conversations/${chat}/messages`,
    JSON.stringify({ text: questions[(__VU + __ITER) % questions.length], route: "/dashboard" }),
    { headers, tags: { name: "message" } });
  sent++;
  messageTime.add(reply.timings.duration);
  errors.add(!check(reply, { "reply is 200": (r) => r.status === 200 }));
  if (reply.status === 200) answered.add(reply.json("outcome") === "answered");
  // At most ten messages a minute for each person (the server's own limit).
  sleep(4 + Math.random() * 2);
}
