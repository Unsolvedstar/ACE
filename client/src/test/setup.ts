import "@testing-library/jest-dom/vitest";

// jsdom has no layout, and so it doesn't have this either.
Element.prototype.scrollIntoView = () => {};
