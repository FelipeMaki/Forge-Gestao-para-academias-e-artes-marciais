import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { afterEach } from 'vitest';

afterEach(() => {
  cleanup();
  // jsdom keeps cookies across tests in the same file; drop the CSRF cookie between tests.
  document.cookie = 'forge_csrf=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/';
});
