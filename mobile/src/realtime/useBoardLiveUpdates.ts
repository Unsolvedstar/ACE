import { useEffect } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { joinHubGroup } from './hubGroup';

export function useBoardLiveUpdates(boardId: string | null | undefined) {
  const queryClient = useQueryClient();

  useEffect(() => {
    if (!boardId) return;
    return joinHubGroup('/hubs/board', 'JoinBoard', boardId, {
      BoardUpdated: () => {
        queryClient.invalidateQueries({ queryKey: ['boards', boardId, 'tasks'] });
        queryClient.invalidateQueries({ queryKey: ['boards', boardId, 'weekly-summary'] });
      },
    });
  }, [boardId, queryClient]);
}
