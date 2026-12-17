<?php
declare(strict_types=1);
require __DIR__ . '/common.php';

const LIFETIME = 180;
const MAX_ROOMS = 10000;

$room = $_GET['room'] ?? '';
$slot = $_GET['slot'] ?? '';
if (!preg_match('/^[0-9A-F]{32}$/D', $room) || !in_array($slot, ['response', 'accept'], true)) reply(404);

$data = data_dir();
rate_limit($data);
$now = time();

if (random_int(1, 20) === 1) {
    foreach (array_merge(glob("$data/room-*") ?: [], glob("$data/rate-*") ?: []) as $file) {
        if ($now - (int)@filemtime($file) > 600) @unlink($file);
    }
    foreach (glob("$data/bell-*") ?: [] as $file) {
        if ($now - (int)@filemtime($file) > 30 * 86400) @unlink($file);
    }
}

$file = "$data/room-$room.json";
$method = $_SERVER['REQUEST_METHOD'] ?? 'GET';

if ($method === 'PUT' || $method === 'POST') {
    $message = read_body();
    if (!file_exists($file) && count(glob("$data/room-*.json") ?: []) >= MAX_ROOMS) reply(503);
    $status = with_locked_json($file, function ($entry) use ($slot, $message, $now) {
        $entry = $entry ?? ['created' => $now];
        if ($now - (int)$entry['created'] >= LIFETIME) return [null, 400];
        if (isset($entry[$slot])) return [$entry, 409];
        $entry[$slot] = $message;
        return [$entry, 204];
    });
    reply($status);
}

if ($method !== 'GET') reply(405);
if (!file_exists($file)) reply(404);
$message = with_locked_json($file, function ($entry) use ($slot, $now) {
    if ($entry === null || $now - (int)$entry['created'] >= LIFETIME) return [null, null];
    $message = $entry[$slot] ?? null;
    return [($message !== null && $slot === 'accept') ? null : $entry, $message];
});
if ($message === null) reply(404);
reply(200, $message);
