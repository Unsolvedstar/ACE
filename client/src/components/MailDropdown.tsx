import { useCallback, useEffect, useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import { Mail } from "lucide-react";
import { getMyNotifications } from "../api/notifications";
import { formatDateTime } from "../lib/format";
import { useLoad } from "../lib/useLoad";
import type { NotificationDto } from "../types/notification";
import { EmptyNote, LoadStatus } from "./LoadStatus";

export function MailDropdown() {
  const navigate = useNavigate();
  const [notifications, setNotifications] = useState<NotificationDto[]>([]);
  const [isOpen, setIsOpen] = useState(false);
  const containerRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    function handleClickOutside(event: MouseEvent) {
      if (containerRef.current && !containerRef.current.contains(event.target as Node)) {
        setIsOpen(false);
      }
    }
    document.addEventListener("mousedown", handleClickOutside);
    return () => document.removeEventListener("mousedown", handleClickOutside);
  }, []);

  const load = useCallback(async () => setNotifications(await getMyNotifications()), []);
  const list = useLoad(load, isOpen);

  function handleClick(notification: NotificationDto) {
    setIsOpen(false);
    if (notification.link) {
      navigate(notification.link);
    }
  }

  return (
    <div ref={containerRef} className="relative">
      <button
        type="button"
        onClick={() => setIsOpen(!isOpen)}
        className="flex h-10 w-10 items-center justify-center rounded-md text-slate-500 hover:bg-slate-100 hover:text-slate-700"
        aria-label="Messages"
      >
        <Mail className="h-4 w-4" />
      </button>

      {isOpen && (
        <div className="absolute right-0 z-50 mt-2 w-80 max-w-[calc(100vw-1.5rem)] rounded-lg border border-slate-200 bg-white shadow-lg">
          <div className="border-b border-slate-100 px-4 py-2">
            <p className="text-xs font-semibold uppercase tracking-wide text-slate-500">Messages</p>
          </div>
          <LoadStatus state={list} className="max-h-96 overflow-y-auto">
            {notifications.length === 0 ? (
              <EmptyNote className="px-4 py-8 text-center text-sm text-slate-500">No messages yet.</EmptyNote>
            ) : (
              <ul className="divide-y divide-slate-100">
                {notifications.map((notification) => (
                  <li key={notification.id}>
                    <button
                      type="button"
                      onClick={() => handleClick(notification)}
                      className="flex w-full flex-col items-start gap-0.5 px-4 py-3 text-left text-sm text-slate-600 hover:bg-slate-50"
                    >
                      <span>{notification.message}</span>
                      <span className="text-xs font-normal text-slate-400">
                        {formatDateTime(notification.createdAtUtc)}
                      </span>
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </LoadStatus>
        </div>
      )}
    </div>
  );
}
