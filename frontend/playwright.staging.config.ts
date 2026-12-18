import { defineConfig, devices } from "@playwright/test";
import { RESULTS_DIR, STAGING_BASE_URL } from "./e2e/staging-admin/staging";

/**
 * STAGING-TEST-ADMIN (18 Dec 2026): the admin flows, run for real against staging by the manual workflow
 * .github/workflows/staging-admin-checks.yml, signed in as the staging-only test admin (docs/infra/staging-environment.md,
 * "Staging test admin"). No web server and no mocks: this is the real staging site.
 *
 * D8: no trace, no video and no HTML report, because a trace records every `fill` value, the admin password included.
 * The specs take named screenshots themselves (never of the sign-in page), and the result is a JSON file. The default
 * playwright.config.ts ignores e2e/staging-admin/**, so CI's normal e2e run never touches staging.
 */
const requested = process.env.PLAYWRIGHT_BASE_URL?.replace(/\/+$/, "");
if (requested && requested !== STAGING_BASE_URL) {
  throw new Error(`The staging admin checks run only against ${STAGING_BASE_URL}, never ${requested}.`);
}

export default defineConfig({
  testDir: "./e2e/staging-admin",
  fullyParallel: false,
  workers: 1,
  // A retry would sign in again and create a second QA studio; a failure is read from its screenshot instead.
  retries: 0,
  forbidOnly: true,
  timeout: 90_000,
  outputDir: `${RESULTS_DIR}/output`,
  reporter: [["list"], ["json", { outputFile: `${RESULTS_DIR}/results.json` }]],
  use: {
    ...devices["Desktop Chrome"],
    colorScheme: "light",
    baseURL: STAGING_BASE_URL,
    trace: "off",
    video: "off",
    screenshot: "off",
  },
});
