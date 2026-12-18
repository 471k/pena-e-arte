/**
 * STAGING-TEST-ADMIN (18 Dec 2026): the only host the staging admin checks ever run against. Production is never a
 * target: playwright.staging.config.ts refuses any other PLAYWRIGHT_BASE_URL, and the test admin exists only on
 * staging (StagingTestAdminSeeder throws anywhere else).
 */
export const STAGING_BASE_URL = "https://staging.tattooos.co";

/** Where the run writes its screenshots and result file; the workflow uploads it only after the leak check. */
export const RESULTS_DIR = "staging-admin-results";
