import { useCallback, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { ArrowLeft, Folder as FolderIcon, Plus } from "lucide-react";
import { useAuth } from "../auth/AuthContext";
import { getSpaceById } from "../api/spaces";
import { createFolder, getFoldersForSpace } from "../api/folders";
import { createBoard, getMyBoards, moveBoard } from "../api/boards";
import { extractErrorMessage } from "../api/client";
import { MoveBoardMenu } from "../components/workspace/MoveBoardMenu";
import { BoardCard } from "../components/boards/BoardCard";
import { Dialog } from "../components/Dialog";
import { EmptyNote, LoadStatus } from "../components/LoadStatus";
import { useToast } from "../components/ToastProvider";
import { useAction } from "../lib/useAction";
import { useLoad } from "../lib/useLoad";
import { BoardPriority } from "../types/board";
import type { BoardDto } from "../types/board";
import type { FolderDto } from "../types/folder";
import type { SpaceDto } from "../types/space";

const inputClasses =
  "rounded-lg border border-slate-200 bg-slate-50 px-3 py-2 text-sm text-slate-900 placeholder:text-slate-400 focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15";

export function SpaceDetailPage() {
  const { spaceId } = useParams<{ spaceId: string }>();
  // The key makes another space start afresh, instead of keeping what was loaded for this one.
  return spaceId ? <SpaceDetail key={spaceId} spaceId={spaceId} /> : null;
}

function SpaceDetail({ spaceId }: { spaceId: string }) {
  const { session } = useAuth();
  const { showSuccess } = useToast();

  const [space, setSpace] = useState<SpaceDto | null>(null);
  const [folders, setFolders] = useState<FolderDto[]>([]);
  const [boards, setBoards] = useState<BoardDto[]>([]);
  const [error, setError] = useState<string | null>(null);

  const [isNewFolderOpen, setIsNewFolderOpen] = useState(false);
  const [newFolderName, setNewFolderName] = useState("");

  const [isNewBoardOpen, setIsNewBoardOpen] = useState(false);
  const [newBoardName, setNewBoardName] = useState("");
  const [newBoardFolderId, setNewBoardFolderId] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);

  const load = useCallback(async () => {
    const [spaceResult, folderResults, boardResults] = await Promise.all([
      getSpaceById(spaceId),
      getFoldersForSpace(spaceId),
      getMyBoards(),
    ]);
    setSpace(spaceResult);
    setFolders(folderResults);
    setBoards(boardResults.filter((b) => b.spaceId === spaceId));
  }, [spaceId]);
  const page = useLoad(load);
  const { act } = useAction(page.reload);

  async function handleCreateFolder() {
    if (!newFolderName.trim()) return;
    setError(null);
    setIsSubmitting(true);
    try {
      await createFolder(spaceId, { spaceId, name: newFolderName });
      setNewFolderName("");
      setIsNewFolderOpen(false);
      showSuccess("The folder was created.");
      await page.reload();
    } catch (err) {
      setError(extractErrorMessage(err));
    } finally {
      setIsSubmitting(false);
    }
  }

  async function handleCreateBoard() {
    if (!newBoardName.trim()) return;
    setError(null);
    setIsSubmitting(true);
    try {
      await createBoard({
        name: newBoardName,
        spaceId,
        folderId: newBoardFolderId || undefined,
        priority: BoardPriority.Normal,
        initialMemberEmployeeIds: [],
      });
      setNewBoardName("");
      setNewBoardFolderId("");
      setIsNewBoardOpen(false);
      showSuccess("The board was created.");
      await page.reload();
    } catch (err) {
      setError(extractErrorMessage(err));
    } finally {
      setIsSubmitting(false);
    }
  }

  async function handleMoveBoard(boardId: string, folderId: string | null) {
    await act(() => moveBoard(boardId, { spaceId, folderId: folderId ?? undefined }));
  }

  const backLink = (
    <Link to="/workspace" className="flex w-fit items-center gap-1 text-xs text-slate-500 hover:text-slate-700">
      <ArrowLeft className="h-3.5 w-3.5" />
      Workspace
    </Link>
  );

  if (!space) {
    return (
      <LoadStatus state={page} className="flex flex-col gap-4">
        {backLink}
        {page.isLoading && <EmptyNote className="text-sm text-slate-500">Loading...</EmptyNote>}
      </LoadStatus>
    );
  }

  const unsortedBoards = boards.filter((b) => b.folderId === null);
  const boardsByFolder = (folderId: string) => boards.filter((b) => b.folderId === folderId);

  // Only its owner can move a board.
  const isMine = (board: BoardDto) => board.ownerEmployeeId === session?.employeeId;
  const renderBoard = (board: BoardDto) => (
    <div key={board.id} className="relative">
      <BoardCard board={board} hasMenu={isMine(board)} />
      {isMine(board) && (
        <div className="absolute right-3 top-3">
          <MoveBoardMenu
            folders={folders}
            currentFolderId={board.folderId}
            onMove={(folderId) => handleMoveBoard(board.id, folderId)}
          />
        </div>
      )}
    </div>
  );

  return (
    <LoadStatus state={page} className="stagger-children flex flex-col gap-6">
      <div>
        {backLink}
        <div className="mt-2 flex flex-wrap items-center justify-between gap-3">
          <div>
            <h2 className="text-lg font-semibold text-slate-900">{space.name}</h2>
            {space.description && <p className="text-xs text-slate-500">{space.description}</p>}
          </div>
          <div className="flex gap-2">
            <button
              type="button"
              onClick={() => setIsNewFolderOpen(true)}
              className="flex items-center gap-1.5 rounded-lg border border-slate-300 px-3 py-2 text-xs font-semibold text-slate-700 hover:bg-slate-100"
            >
              <FolderIcon className="h-3.5 w-3.5" />
              New folder
            </button>
            <button
              type="button"
              onClick={() => setIsNewBoardOpen(true)}
              className="flex items-center gap-1.5 rounded-lg bg-gold-600 px-4 py-2 text-sm font-semibold text-white hover:bg-gold-500"
            >
              <Plus className="h-4 w-4" />
              New board
            </button>
          </div>
        </div>
      </div>

      {isNewFolderOpen && (
        <Dialog title="New folder" width="max-w-sm">
          <input
            autoFocus
            placeholder="Folder name"
            value={newFolderName}
            onChange={(e) => setNewFolderName(e.target.value)}
            className={`${inputClasses} w-full`}
          />
          {error && <p className="mt-2 text-xs text-red-600">{error}</p>}
          <div className="mt-4 flex items-center gap-2">
            <button
              type="button"
              onClick={handleCreateFolder}
              disabled={isSubmitting || !newFolderName.trim()}
              className="rounded-md bg-gold-600 px-4 py-2 text-sm font-medium text-white disabled:opacity-50"
            >
              {isSubmitting ? "Creating..." : "Create"}
            </button>
            <button
              type="button"
              onClick={() => {
                setIsNewFolderOpen(false);
                setNewFolderName("");
                setError(null);
              }}
              className="text-xs text-slate-500 hover:text-slate-600"
            >
              Cancel
            </button>
          </div>
        </Dialog>
      )}

      {isNewBoardOpen && (
        <Dialog title="New board" width="max-w-sm">
          <div className="flex flex-col gap-3">
            <input
              autoFocus
              placeholder="Board name"
              value={newBoardName}
              onChange={(e) => setNewBoardName(e.target.value)}
              className={inputClasses}
            />
            <select
              value={newBoardFolderId}
              onChange={(e) => setNewBoardFolderId(e.target.value)}
              className={inputClasses}
            >
              <option value="">Directly in space</option>
              {folders.map((folder) => (
                <option key={folder.id} value={folder.id}>
                  {folder.name}
                </option>
              ))}
            </select>
          </div>
          {error && <p className="mt-2 text-xs text-red-600">{error}</p>}
          <div className="mt-4 flex items-center gap-2">
            <button
              type="button"
              onClick={handleCreateBoard}
              disabled={isSubmitting || !newBoardName.trim()}
              className="rounded-md bg-gold-600 px-4 py-2 text-sm font-medium text-white disabled:opacity-50"
            >
              {isSubmitting ? "Creating..." : "Create"}
            </button>
            <button
              type="button"
              onClick={() => {
                setIsNewBoardOpen(false);
                setNewBoardName("");
                setNewBoardFolderId("");
                setError(null);
              }}
              className="text-xs text-slate-500 hover:text-slate-600"
            >
              Cancel
            </button>
          </div>
        </Dialog>
      )}

      {folders.map((folder) => {
        const folderBoards = boardsByFolder(folder.id);
        return (
          <div key={folder.id} className="flex flex-col gap-3">
            <div className="flex items-center gap-2 text-sm font-semibold text-slate-700">
              <FolderIcon className="h-4 w-4 text-slate-400" />
              {folder.name}
            </div>
            {folderBoards.length === 0 ? (
              <p className="text-xs text-slate-400">No boards in this folder yet.</p>
            ) : (
              <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-3">
                {folderBoards.map(renderBoard)}
              </div>
            )}
          </div>
        );
      })}

      <div className="flex flex-col gap-3">
        <div className="text-sm font-semibold text-slate-700">Unsorted</div>
        {unsortedBoards.length === 0 ? (
          <p className="text-xs text-slate-400">No boards directly in this space.</p>
        ) : (
          <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-3">
            {unsortedBoards.map(renderBoard)}
          </div>
        )}
      </div>
    </LoadStatus>
  );
}
