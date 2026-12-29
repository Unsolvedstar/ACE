import { QueryClient } from "@tanstack/react-query";
import { isTimeout } from "./api/client";

export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      // Once more, unless they have already been waiting for as long as loading something may take.
      retry: (failures, error) => failures < 1 && !isTimeout(error),
    },
  },
});
