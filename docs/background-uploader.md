# CloudInstall Background Uploader

The background uploader is a separate Windows desktop application. It is intentionally independent of the browser so a website tab can be closed without stopping an upload.

## How it works

1. Start `CloudInstall.Uploader.exe` and sign in with the same CloudInstall account.
2. Select the destination package.
3. Choose a source folder. The uploader reads files directly from their original paths; it does not copy multi-gigabyte files into a staging folder.
4. Click **Start / resume queue**.
5. Closing the uploader window hides it to the Windows notification area. The upload worker keeps running. Use the tray icon to reopen the window.
6. If the network or S3 connection fails, the current file remains in the queue and the worker retries. Successfully uploaded multipart parts are recorded in a local queue file, so a restart can continue from the last saved part after signing in again.

Queue metadata is stored under:
`%LOCALAPPDATA%\CloudInstall\Uploader\queue.json`

The original source files must remain at the same paths until their uploads finish. The app must remain running in the notification area; choosing **Exit** stops the worker. To resume after a Windows restart, launch the uploader, sign in, and click **Start / resume queue**.

## Large-file multipart sizing

The API chooses a part size large enough to keep every S3 multipart upload within the 10,000-part limit, while retaining a 64 MiB minimum. The API still enforces the S3 maximum object size of 5 TiB; "infinite" upload size is not possible with S3.

## Important current limitation

This is the first background-upload implementation. It has its own folder picker and queue; the existing website's browser file picker has not yet been wired to hand jobs to this local application. Until that integration is completed, start uploads from the Background Uploader app rather than the website. The website can be closed while uploads started in this app continue.

The app currently requires a sign-in after restarting Windows or reopening the application. Saved queue entries and completed part ETags are retained locally; authentication tokens are not written to disk.
