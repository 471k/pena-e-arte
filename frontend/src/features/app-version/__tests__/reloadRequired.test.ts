import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { combineReducers, configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { publicApi } from "@/features/public/publicApi";
import { savedImagesApi } from "@/features/public/savedImagesApi";
import { filesApi } from "@/shared/api/filesApi";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import appVersionReducer, { selectUpdateAvailable } from "../appVersionSlice";
import { CLIENT_RELOAD_REQUIRED, isReloadRequiredError } from "../reloadRequired";

// The answer the API gives a tab that asks for an upload URL without the file's size (R2Service ->
// ClientReloadRequiredException -> ExceptionMiddleware). The sentence is UploadLimits.SizeRequiredMessage.
const RELOAD_ANSWER = {
  status: 422, message: "Please reload this page, then choose the file again.", code: "CLIENT_RELOAD_REQUIRED",
};
const TOO_LARGE_ANSWER = { status: 422, message: "This file is too large. Files can be up to 25 MB." };

const server = setupServer();
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

function makeStore() {
  return configureStore({
    reducer: combineReducers({
      auth:       authReducer,
      ui:         uiReducer,
      appVersion: appVersionReducer,
      [publicApi.reducerPath]:       publicApi.reducer,
      [savedImagesApi.reducerPath]:  savedImagesApi.reducer,
      [filesApi.reducerPath]:        filesApi.reducer,
      [appointmentsApi.reducerPath]: appointmentsApi.reducer,
    }),
    middleware: (getDefault) => getDefault().concat(
      publicApi.middleware, savedImagesApi.middleware, filesApi.middleware, appointmentsApi.middleware,
    ),
  });
}

describe("isReloadRequiredError", () => {
  it("is true for an answer carrying the code, whatever its status or sentence", () => {
    expect(isReloadRequiredError({ status: 422, data: RELOAD_ANSWER })).toBe(true);
    expect(isReloadRequiredError({ status: 409, data: { code: CLIENT_RELOAD_REQUIRED, message: "Anything." } })).toBe(true);
  });

  it("is false for every other error: another code, no code, the sentence alone, no body, a network failure", () => {
    expect(isReloadRequiredError(undefined)).toBe(false);
    expect(isReloadRequiredError({ status: 422, data: TOO_LARGE_ANSWER })).toBe(false);
    expect(isReloadRequiredError({ status: 422, data: { message: RELOAD_ANSWER.message } })).toBe(false);
    expect(isReloadRequiredError({ status: 403, data: { code: "PLAN_LIMIT_EXCEEDED" } })).toBe(false);
    expect(isReloadRequiredError({ status: 422, data: undefined })).toBe(false);
    expect(isReloadRequiredError({ status: 422, data: null })).toBe(false);
    expect(isReloadRequiredError({ status: 422, data: "CLIENT_RELOAD_REQUIRED" })).toBe(false);
    expect(isReloadRequiredError({ status: "FETCH_ERROR", error: "TypeError: Failed to fetch" })).toBe(false);
    expect(isReloadRequiredError({ status: "PARSING_ERROR", originalStatus: 422, data: "CLIENT_RELOAD_REQUIRED", error: "x" })).toBe(false);
  });

  it("names the code the API sends", () => {
    expect(CLIENT_RELOAD_REQUIRED).toBe("CLIENT_RELOAD_REQUIRED");
  });
});

// The three places an upload URL is asked for each go through a different api slice, and two different base
// queries. Each must turn the bar on, and each must still hand the caller the API's own answer.
describe("the reload answer turns the bar on, on every upload path", () => {
  it("the guest booking upload (publicApi, its own base query)", async () => {
    server.use(http.post("http://localhost/api/v1/public/studios/ink-and-iron/booking/presign",
      () => HttpResponse.json(RELOAD_ANSWER, { status: 422 })));
    const store = makeStore();
    expect(selectUpdateAvailable(store.getState())).toBe(false);

    const result = await store.dispatch(publicApi.endpoints.presignGuestUpload.initiate(
      { slug: "ink-and-iron", contentType: "image/jpeg", category: "reference", sizeBytes: 1024 },
    ));

    expect(selectUpdateAvailable(store.getState())).toBe(true);
    expect(result.error).toMatchObject({ status: 422, data: { message: RELOAD_ANSWER.message } });
  });

  it("the signed-in upload (filesApi, the shared base query)", async () => {
    server.use(http.post("http://localhost/api/v1/files/presign", () => HttpResponse.json(RELOAD_ANSWER, { status: 422 })));
    const store = makeStore();

    const result = await store.dispatch(filesApi.endpoints.presignUpload.initiate(
      { objectKey: "designs/a.png", contentType: "image/png", sizeBytes: 1024 },
    ));

    expect(selectUpdateAvailable(store.getState())).toBe(true);
    expect(result.error).toMatchObject({ status: 422, data: { message: RELOAD_ANSWER.message } });
  });

  it("a client's appointment photo (appointmentsApi, the shared base query)", async () => {
    server.use(http.post("http://localhost/api/v1/appointments/mine/appt-0001/attachments/presign",
      () => HttpResponse.json(RELOAD_ANSWER, { status: 422 })));
    const store = makeStore();

    await store.dispatch(appointmentsApi.endpoints.presignMyAppointmentImage.initiate(
      { id: "appt-0001", contentType: "image/png", sizeBytes: 1024 },
    ));

    expect(selectUpdateAvailable(store.getState())).toBe(true);
  });

  it("the saved-images slice (its own base query) as well", async () => {
    server.use(http.get("http://localhost/api/v1/saved-images/ids", () => HttpResponse.json(RELOAD_ANSWER, { status: 422 })));
    const store = makeStore();

    await store.dispatch(savedImagesApi.endpoints.getSavedImageIds.initiate());

    expect(selectUpdateAvailable(store.getState())).toBe(true);
  });

  it("an ordinary refusal on the same path (file too large) does not", async () => {
    server.use(
      http.post("http://localhost/api/v1/public/studios/ink-and-iron/booking/presign",
        () => HttpResponse.json(TOO_LARGE_ANSWER, { status: 422 })),
      http.post("http://localhost/api/v1/files/presign", () => HttpResponse.json(TOO_LARGE_ANSWER, { status: 422 })),
    );
    const store = makeStore();

    await store.dispatch(publicApi.endpoints.presignGuestUpload.initiate(
      { slug: "ink-and-iron", contentType: "image/jpeg", category: "reference", sizeBytes: 99_000_000 },
    ));
    await store.dispatch(filesApi.endpoints.presignUpload.initiate(
      { objectKey: "designs/a.png", contentType: "image/png", sizeBytes: 99_000_000 },
    ));

    expect(selectUpdateAvailable(store.getState())).toBe(false);
    expect(store.getState().appVersion).toEqual({ liveCommit: null, liveBuild: null, reloadRequiredByApi: false });
  });

  it("a successful answer does not", async () => {
    server.use(http.post("http://localhost/api/v1/files/presign",
      () => HttpResponse.json({ uploadUrl: "https://uploads.example.test/put", publicUrl: "https://files.example.test/a.png" })));
    const store = makeStore();

    const result = await store.dispatch(filesApi.endpoints.presignUpload.initiate(
      { objectKey: "designs/a.png", contentType: "image/png", sizeBytes: 1024 },
    ));

    expect(result.data).toEqual({ uploadUrl: "https://uploads.example.test/put", publicUrl: "https://files.example.test/a.png" });
    expect(selectUpdateAvailable(store.getState())).toBe(false);
  });
});
